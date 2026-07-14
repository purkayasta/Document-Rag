using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Pgvector;
using Document_Rag.Api.Dtos.Request;
using Document_Rag.Api.Dtos.Response;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;
using Document_Rag.Services.Options;
using Document_Rag.Services.Services;

namespace Document_Rag.Api.Endpoints;

public static class SessionEndpoints
{
    public static void MapSessionEndpoints(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Document_Rag.Api.Sessions");

        // POST /sessions — start a new conversation
        app.MapPost("/sessions", async (AppDbContext db) =>
        {
            var session = new Session();
            db.Sessions.Add(session);
            await db.SaveChangesAsync();

            logger.LogInformation("Created session {SessionId}", session.Id);
            return Results.Created($"/sessions/{session.Id}", new CreateSessionResponse(session.Id, session.Title, session.CreatedAt));
        });

        // GET /sessions — sidebar list, newest-active-first with a preview
        app.MapGet("/sessions", async (AppDbContext db) =>
        {
            var sessions = await db.Sessions
                .OrderByDescending(s => s.UpdatedAt)
                .Select(s => new SessionListItemResponse(
                    s.Id,
                    s.Title,
                    s.CreatedAt,
                    s.UpdatedAt,
                    s.Messages.Count(),
                    s.Messages
                        .Where(m => m.Role == MessageRole.Assistant)
                        .OrderByDescending(m => m.CreatedAt)
                        .Select(m => m.Content.Substring(0, Math.Min(m.Content.Length, 80)))
                        .FirstOrDefault()))
                .ToListAsync();

            return Results.Ok(sessions);
        });

        // GET /sessions/{id} — session + ordered messages
        app.MapGet("/sessions/{sessionId:long}", async (long sessionId, AppDbContext db) =>
        {
            var session = await db.Sessions
                .Include(s => s.Messages.OrderBy(m => m.CreatedAt))
                .FirstOrDefaultAsync(s => s.Id == sessionId);

            if (session is null) return Results.NotFound();

            return Results.Ok(new SessionDetailResponse(
                session.Id,
                session.Title,
                session.CreatedAt,
                session.UpdatedAt,
                session.Messages.Select(m => new MessageResponse(m.Id, m.Role, m.Content, m.CreatedAt))));
        });

        // PATCH /sessions/{id} — rename
        app.MapPatch("/sessions/{sessionId:long}", async (long sessionId, RenameSessionRequest request, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200)
                return Results.BadRequest("Title must be between 1 and 200 characters.");

            var session = await db.Sessions.FindAsync(sessionId);
            if (session is null) return Results.NotFound();

            session.Title = request.Title.Trim();
            await db.SaveChangesAsync();   // AppDbContext stamps UpdatedAt (session is now Modified)

            logger.LogInformation("Renamed session {SessionId}", session.Id);
            return Results.Ok(new RenameSessionResponse(session.Id, session.Title, session.UpdatedAt));
        });

        // DELETE /sessions/{id} — cascade deletes all Messages via FK
        app.MapDelete("/sessions/{sessionId:long}", async (long sessionId, AppDbContext db) =>
        {
            var session = await db.Sessions.FindAsync(sessionId);
            if (session is null) return Results.NotFound();

            db.Sessions.Remove(session);
            await db.SaveChangesAsync();

            logger.LogInformation("Deleted session {SessionId}", sessionId);
            return Results.NoContent();
        });

        // GET /sessions/{id}/messages — load a conversation
        app.MapGet("/sessions/{sessionId:long}/messages", async (long sessionId, AppDbContext db) =>
        {
            var exists = await db.Sessions.AnyAsync(s => s.Id == sessionId);
            if (!exists) return Results.NotFound();

            var messages = await db.Messages
                .Where(m => m.SessionId == sessionId)
                .OrderBy(m => m.CreatedAt)
                .Select(m => new MessageResponse(m.Id, m.Role, m.Content, m.CreatedAt))
                .ToListAsync();

            return Results.Ok(messages);
        });

        // POST /sessions/{id}/messages — RAG turn, streamed back token-by-token via SSE
        app.MapPost("/sessions/{sessionId:long}/messages", async (
            long sessionId,
            MessageRequest request,
            AppDbContext db,
            IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
            AIAgent agent,
            VectorSearchService vectorSearch,
            PromptBuilder promptBuilder,
            IOptions<OllamaOptions> ollamaOptions,
            IOptions<RagOptions> ragOptions,
            HttpResponse response) =>
        {
            var session = await db.Sessions.FindAsync(sessionId);
            if (session is null) return Results.NotFound();

            logger.LogInformation("Message received in session {SessionId}", sessionId);

            // Prior turns (before this one) — the source of truth for conversation history.
            var priorMessages = await db.Messages
                .Where(m => m.SessionId == sessionId)
                .OrderBy(m => m.CreatedAt)
                .Select(m => new { m.Role, m.Content })
                .ToListAsync();

            // 1. Persist the user message (raw question, never the RAG context).
            var userMessage = new Message { SessionId = sessionId, Role = MessageRole.User, Content = request.Content };
            db.Messages.Add(userMessage);
            db.Update(session);   // bump UpdatedAt
            await db.SaveChangesAsync();

            // 2. Embed the question.
            var embedding = await embeddingGenerator.GenerateVectorAsync(request.Content);
            var queryVector = new Vector(embedding.ToArray());

            // 3. Vector search + 4. per-turn context (null => nothing relevant enough).
            var chunks = await vectorSearch.SearchAsync(queryVector);
            var turnContext = promptBuilder.BuildTurnContext(chunks);

            // 5. SSE headers.
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers.Connection = "keep-alive";

            // No-context short-circuit — skip the agent, save a canned reply.
            if (turnContext is null)
            {
                var noContextMsg = new Message
                {
                    SessionId = sessionId,
                    Role = MessageRole.Assistant,
                    Content = "I couldn't find relevant information in the uploaded documents to answer that question."
                };
                db.Messages.Add(noContextMsg);
                await db.SaveChangesAsync();

                await WriteEvent(response, new { type = "done", messageId = noContextMsg.Id, noContext = true });
                return Results.Empty;
            }

            // 6. Reconstruct the conversation for this turn from the Messages table (the source of truth).
            //    Prior plain turns become history; the RAG context rides only on the current message, so
            //    retrieved chunks never accumulate into future turns.
            // Newest-first trim to a rough token budget (~4 chars/token), kept in chronological order.
            // ponytail: char estimate, not a real tokenizer — swap in a token counter if it drifts.
            var budgetChars = ragOptions.Value.MaxHistoryTokens * 4;
            var messages = new List<ChatMessage>();
            foreach (var m in Enumerable.Reverse(priorMessages))
            {
                budgetChars -= m.Content.Length;
                if (budgetChars < 0) break;
                messages.Add(new ChatMessage(
                    m.Role == MessageRole.User ? ChatRole.User : ChatRole.Assistant, m.Content));
            }
            messages.Reverse();
            messages.Add(new ChatMessage(ChatRole.User, $"{turnContext}\n\nQuestion: {request.Content}"));

            var runOptions = new ChatClientAgentRunOptions(new ChatOptions
            {
                MaxOutputTokens = ragOptions.Value.ReservedAnswerTokens,
                // Pin Ollama's window explicitly — it otherwise defaults to ~2-4K and silently drops
                // the oldest tokens (system rules + chunks first), defeating the grounding.
                AdditionalProperties = new() { ["num_ctx"] = ollamaOptions.Value.NumCtx }
            });

            var agentSession = await agent.CreateSessionAsync();
            var fullResponse = new StringBuilder();

            await foreach (var update in agent.RunStreamingAsync(messages, agentSession, runOptions))
            {
                if (string.IsNullOrEmpty(update.Text)) continue;
                fullResponse.Append(update.Text);
                await WriteEvent(response, new { type = "token", content = update.Text });
            }

            // 7. Persist the assembled answer.
            var assistantMessage = new Message
            {
                SessionId = sessionId,
                Role = MessageRole.Assistant,
                Content = fullResponse.ToString()
            };
            db.Messages.Add(assistantMessage);
            await db.SaveChangesAsync();

            logger.LogInformation("Streamed answer for session {SessionId} ({Length} chars)", sessionId, fullResponse.Length);

            // 8. Done event.
            await WriteEvent(response, new { type = "done", messageId = assistantMessage.Id });

            // 9. Auto-title the conversation on the first exchange (fire and forget).
            if (session.Title == "New Conversation")
                _ = GenerateSessionTitleAsync(session, request.Content, agent, db, logger);

            return Results.Empty;
        });
    }

    private static async Task WriteEvent(HttpResponse response, object payload)
    {
        await response.WriteAsync($"data: {JsonSerializer.Serialize(payload)}\n\n");
        await response.Body.FlushAsync();
    }

    private static async Task GenerateSessionTitleAsync(Session session, string firstQuestion, AIAgent agent, AppDbContext db, ILogger logger)
    {
        try
        {
            var titleSession = await agent.CreateSessionAsync();
            var result = await agent.RunAsync(
                "Generate a concise 4-6 word title for a conversation that starts with the following question. " +
                "Return ONLY the title. No quotes, no punctuation at the end.\n\n" + firstQuestion,
                titleSession);

            var title = result.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(title))
            {
                session.Title = title[..Math.Min(title.Length, 100)];
                await db.SaveChangesAsync();
                logger.LogInformation("Generated title for session {SessionId}", session.Id);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Title generation failed for session {SessionId} — staying as \"New Conversation\".", session.Id);
        }
    }
}
