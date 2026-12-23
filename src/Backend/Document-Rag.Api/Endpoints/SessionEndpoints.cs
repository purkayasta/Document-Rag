using System.Runtime.CompilerServices;
using Document_Rag.Api.Dtos.Request;
using Document_Rag.Api.Dtos.Response;
using Document_Rag.Services.Chat;
using Document_Rag.Services.Infrastructure.Entities;
using Document_Rag.Services.Models.Chat;
using Document_Rag.Services.Sessions;

namespace Document_Rag.Api.Endpoints;

public static class SessionEndpoints
{
    public static void MapSessionEndpoints(this WebApplication app)
    {
        app.MapPost("/sessions", async (ISessionService sessions, CancellationToken cancellationToken) =>
        {
            var session = await sessions.CreateSessionAsync(cancellationToken);
            return Results.Created($"/sessions/{session.Id}", new CreateSessionResponse(session.Id, session.Title, session.CreatedAt));
        });

        app.MapGet("/sessions", async (int? page, int? pageSize, ISessionService sessions, CancellationToken cancellationToken) =>
        {
            var result = await sessions.GetSessionsAsync(page ?? 1, pageSize ?? 20, cancellationToken);
            var items = result.Items.Select(s => new SessionListItemResponse(
                s.Id, s.Title, s.CreatedAt, s.UpdatedAt, s.MessageCount, s.LastAssistantPreview)).ToList();

            return Results.Ok(new PagedResponse<SessionListItemResponse>(
                items, result.Page, result.PageSize, result.TotalCount, result.TotalPages));
        });

        app.MapGet("/sessions/{sessionId:long}", async (long sessionId, ISessionService sessions, CancellationToken cancellationToken) =>
        {
            var session = await sessions.GetSessionWithMessagesAsync(sessionId, cancellationToken);
            if (session is null) return Results.NotFound();

            return Results.Ok(new SessionDetailResponse(
                session.Id,
                session.Title,
                session.CreatedAt,
                session.UpdatedAt,
                session.Messages.Select(ToMessageResponse)));
        });

        app.MapPatch("/sessions/{sessionId:long}", async (long sessionId, RenameSessionRequest request, ISessionService sessions, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200)
                return Results.BadRequest("Title must be between 1 and 200 characters.");

            var session = await sessions.RenameSessionAsync(sessionId, request.Title, cancellationToken);
            if (session is null) return Results.NotFound();

            return Results.Ok(new RenameSessionResponse(session.Id, session.Title, session.UpdatedAt));
        });

        app.MapPost("/sessions/{sessionId:long}/title", async (long sessionId, ISessionService sessions, CancellationToken cancellationToken) =>
        {
            var session = await sessions.GenerateTitleAsync(sessionId, cancellationToken);
            if (session is null) return Results.NotFound();

            return Results.Ok(new RenameSessionResponse(session.Id, session.Title, session.UpdatedAt));
        });

        app.MapDelete("/sessions/{sessionId:long}", async (long sessionId, ISessionService sessions, CancellationToken cancellationToken) =>
            await sessions.DeleteSessionAsync(sessionId, cancellationToken) ? Results.NoContent() : Results.NotFound());

        app.MapGet("/sessions/{sessionId:long}/messages", async (long sessionId, ISessionService sessions, CancellationToken cancellationToken) =>
        {
            var messages = await sessions.GetMessagesAsync(sessionId, cancellationToken);
            if (messages is null) return Results.NotFound();

            return Results.Ok(messages.Select(ToMessageResponse));
        });

        // SSE reply: {"type":"progress"|"token"|"done"|"error", ...} events. Validation happens before the
        // stream starts, because the status code can't change once the first event is written.
        app.MapPost("/sessions/{sessionId:long}/messages", async (
            long sessionId,
            MessageRequest request,
            IChatService chat,
            ISessionService sessions,
            ILogger<Program> logger,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseMode(request.Mode, out var mode))
                return Results.BadRequest("Mode must be 'search' or 'scan'.");

            if (!await sessions.SessionExistsAsync(sessionId, cancellationToken)) return Results.NotFound();

            var events = chat.StreamAnswerAsync(sessionId, request.Content, mode, cancellationToken);
            return TypedResults.ServerSentEvents(ToReplyEventsAsync(events, sessionId, logger, cancellationToken));
        });
    }

    /// <summary>
    /// Maps chat events to their wire shape. A failure mid-stream becomes a final "error" event; a client
    /// disconnect just ends the stream. (The loop is hand-rolled because C# can't yield inside try/catch.)
    /// </summary>
    private static async IAsyncEnumerable<object> ToReplyEventsAsync(
        IAsyncEnumerable<ChatStreamEvent> events,
        long sessionId,
        ILogger logger,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var enumerator = events.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            object? payload;
            var failed = false;
            try
            {
                if (!await enumerator.MoveNextAsync()) yield break;
                payload = ToReplyEvent(enumerator.Current);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation("Client disconnected; stopped streaming for session {SessionId}", sessionId);
                yield break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Streaming chat failed for session {SessionId}", sessionId);
                payload = null;
                failed = true;
            }

            if (failed)
            {
                yield return new { type = "error", message = "Failed to generate a response. Please try again." };
                yield break;
            }
            if (payload is not null) yield return payload;
        }
    }

    private static object? ToReplyEvent(ChatStreamEvent evt) => evt switch
    {
        ChatProgress progress => new { type = "progress", @checked = progress.Checked, total = progress.Total },
        ChatToken token => new { type = "token", content = token.Content },
        ChatCompleted { NoContext: true } done => new
        {
            type = "done",
            messageId = done.MessageId,
            noContext = true,
            searchTokens = done.SearchTokens
        },
        ChatCompleted done => new
        {
            type = "done",
            messageId = done.MessageId,
            promptTokens = done.PromptTokens,
            completionTokens = done.CompletionTokens,
            searchTokens = done.SearchTokens,
            citations = done.Citations?.Select(c => new CitationResponse(c.DocumentId, c.FileName, c.Relevance))
        },
        _ => null
    };

    private static bool TryParseMode(string? value, out ChatMode mode)
    {
        mode = ChatMode.Search;
        switch (value?.ToLowerInvariant())
        {
            case null or "search": return true;
            case "scan": mode = ChatMode.Scan; return true;
            default: return false;
        }
    }

    private static MessageResponse ToMessageResponse(Message m) =>
        new(m.Id, m.Role, m.Content, m.CreatedAt, m.PromptTokens, m.CompletionTokens,
            m.Citations.Select(c => new CitationResponse(c.DocumentId, c.FileName, c.Relevance)), m.SearchTokens);
}
