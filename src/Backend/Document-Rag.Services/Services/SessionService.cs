using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Services;

public record SessionSummary(
    long Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int MessageCount,
    string? LastAssistantPreview);

public interface ISessionService
{
    Task<Session> CreateSessionAsync();
    Task<IReadOnlyList<SessionSummary>> GetSessionsAsync();
    Task<Session?> GetSessionWithMessagesAsync(long sessionId);
    Task<Session?> RenameSessionAsync(long sessionId, string title);
    Task<bool> DeleteSessionAsync(long sessionId);
    Task<IReadOnlyList<Message>?> GetMessagesAsync(long sessionId);
    Task<Message> AddMessageAsync(long sessionId, MessageRole role, string content,
        int? promptTokens = null, int? completionTokens = null);
    Task<bool> SessionExistsAsync(long sessionId);
}

public class SessionService(AppDbContext db, ISessionCache sessionCache, ILogger<SessionService> logger) : ISessionService
{
    public async Task<Session> CreateSessionAsync()
    {
        var session = new Session();
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        sessionCache.SetSession(session);

        logger.LogInformation("Created session {SessionId}", session.Id);
        return session;
    }

    public async Task<IReadOnlyList<SessionSummary>> GetSessionsAsync() =>
        await db.Sessions
            .OrderByDescending(s => s.UpdatedAt)
            .Select(s => new SessionSummary(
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

    public async Task<Session?> GetSessionWithMessagesAsync(long sessionId)
    {
        var session = await sessionCache.GetOrLoadSessionAsync(sessionId, () => LoadSessionFromDbAsync(sessionId));
        if (session is null) return null;

        session.Messages = await sessionCache.GetOrLoadMessagesAsync(sessionId, () => LoadMessagesFromDbAsync(sessionId));
        return session;
    }

    public async Task<Session?> RenameSessionAsync(long sessionId, string title)
    {
        var session = await db.Sessions.FindAsync(sessionId);
        if (session is null) return null;

        session.Title = title.Trim();
        await db.SaveChangesAsync();
        sessionCache.SetSession(session);

        logger.LogInformation("Renamed session {SessionId}", session.Id);
        return session;
    }

    public async Task<bool> DeleteSessionAsync(long sessionId)
    {
        var session = await db.Sessions.FindAsync(sessionId);
        if (session is null) return false;

        db.Sessions.Remove(session);
        await db.SaveChangesAsync();
        sessionCache.Invalidate(sessionId);

        logger.LogInformation("Deleted session {SessionId}", sessionId);
        return true;
    }

    public async Task<IReadOnlyList<Message>?> GetMessagesAsync(long sessionId)
    {
        var session = await sessionCache.GetOrLoadSessionAsync(sessionId, () => LoadSessionFromDbAsync(sessionId));
        if (session is null) return null;

        return await sessionCache.GetOrLoadMessagesAsync(sessionId, () => LoadMessagesFromDbAsync(sessionId));
    }

    public async Task<Message> AddMessageAsync(long sessionId, MessageRole role, string content,
        int? promptTokens = null, int? completionTokens = null)
    {
        var messages = await sessionCache.GetOrLoadMessagesAsync(sessionId, () => LoadMessagesFromDbAsync(sessionId));

        var message = new Message
        {
            SessionId = sessionId,
            Role = role,
            Content = content,
            PromptTokens = promptTokens,
            CompletionTokens = completionTokens
        };
        messages.Add(message);

        var session = await sessionCache.GetOrLoadSessionAsync(sessionId, () => LoadSessionFromDbAsync(sessionId));
        if (session is not null) db.Update(session);

        db.Messages.Add(message);
        await db.SaveChangesAsync();
        if (session is not null) sessionCache.SetSession(session);

        return message;
    }

    public Task<bool> SessionExistsAsync(long sessionId) =>
        db.Sessions.AnyAsync(s => s.Id == sessionId);

    private Task<Session?> LoadSessionFromDbAsync(long sessionId) =>
        db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId);

    private Task<List<Message>> LoadMessagesFromDbAsync(long sessionId) =>
        db.Messages
            .Where(m => m.SessionId == sessionId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync();
}
