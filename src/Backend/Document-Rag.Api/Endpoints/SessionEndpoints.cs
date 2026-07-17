using System.Text.Json;
using Document_Rag.Api.Dtos.Request;
using Document_Rag.Api.Dtos.Response;
using Document_Rag.Services.Services;

namespace Document_Rag.Api.Endpoints;

public static class SessionEndpoints
{
    public static void MapSessionEndpoints(this WebApplication app)
    {
        app.MapPost("/sessions", async (ISessionService sessions) =>
        {
            var session = await sessions.CreateSessionAsync();
            return Results.Created($"/sessions/{session.Id}", new CreateSessionResponse(session.Id, session.Title, session.CreatedAt));
        });

        app.MapGet("/sessions", async (ISessionService sessions) =>
        {
            var summaries = await sessions.GetSessionsAsync();
            return Results.Ok(summaries.Select(s => new SessionListItemResponse(
                s.Id, s.Title, s.CreatedAt, s.UpdatedAt, s.MessageCount, s.LastAssistantPreview)));
        });

        app.MapGet("/sessions/{sessionId:long}", async (long sessionId, ISessionService sessions) =>
        {
            var session = await sessions.GetSessionWithMessagesAsync(sessionId);
            if (session is null) return Results.NotFound();

            return Results.Ok(new SessionDetailResponse(
                session.Id,
                session.Title,
                session.CreatedAt,
                session.UpdatedAt,
                session.Messages.Select(m => new MessageResponse(m.Id, m.Role, m.Content, m.CreatedAt, m.PromptTokens, m.CompletionTokens))));
        });

        app.MapPatch("/sessions/{sessionId:long}", async (long sessionId, RenameSessionRequest request, ISessionService sessions) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200)
                return Results.BadRequest("Title must be between 1 and 200 characters.");

            var session = await sessions.RenameSessionAsync(sessionId, request.Title);
            if (session is null) return Results.NotFound();

            return Results.Ok(new RenameSessionResponse(session.Id, session.Title, session.UpdatedAt));
        });

        app.MapDelete("/sessions/{sessionId:long}", async (long sessionId, ISessionService sessions) =>
            await sessions.DeleteSessionAsync(sessionId) ? Results.NoContent() : Results.NotFound());

        app.MapGet("/sessions/{sessionId:long}/messages", async (long sessionId, ISessionService sessions) =>
        {
            var messages = await sessions.GetMessagesAsync(sessionId);
            if (messages is null) return Results.NotFound();

            return Results.Ok(messages.Select(m => new MessageResponse(m.Id, m.Role, m.Content, m.CreatedAt, m.PromptTokens, m.CompletionTokens)));
        });

        app.MapPost("/sessions/{sessionId:long}/messages", async (
            long sessionId,
            MessageRequest request,
            IChatService chat,
            ISessionService sessions,
            HttpResponse response) =>
        {
            if (!await sessions.SessionExistsAsync(sessionId)) return Results.NotFound();

            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers.Connection = "keep-alive";

            await foreach (var evt in chat.StreamAnswerAsync(sessionId, request.Content))
            {
                switch (evt)
                {
                    case ChatToken token:
                        await WriteEvent(response, new { type = "token", content = token.Content });
                        break;
                    case ChatCompleted done when done.NoContext:
                        await WriteEvent(response, new { type = "done", messageId = done.MessageId, noContext = true });
                        break;
                    case ChatCompleted done:
                        await WriteEvent(response, new { type = "done", messageId = done.MessageId, promptTokens = done.PromptTokens, completionTokens = done.CompletionTokens });
                        break;
                }
            }

            return Results.Empty;
        });
    }

    private static async Task WriteEvent(HttpResponse response, object payload)
    {
        await response.WriteAsync($"data: {JsonSerializer.Serialize(payload)}\n\n");
        await response.Body.FlushAsync();
    }
}
