using Microsoft.Extensions.Caching.Memory;
using Document_Rag.Services.Infrastructure.Entities;

namespace Document_Rag.Services.Sessions;

public interface ISessionCache
{
    /// <summary>Returns the cached session, or loads and caches it via <paramref name="loadFromDb"/> on a miss.</summary>
    Task<Session?> GetOrLoadSessionAsync(long sessionId, Func<Task<Session?>> loadFromDb);

    /// <summary>Returns the cached messages for a session, or loads and caches them via <paramref name="loadFromDb"/> on a miss.</summary>
    Task<List<Message>> GetOrLoadMessagesAsync(long sessionId, Func<Task<List<Message>>> loadFromDb);

    /// <summary>Writes or overwrites the cached session entry.</summary>
    void SetSession(Session session);

    /// <summary>Removes a session and its cached messages from the cache.</summary>
    void Invalidate(long sessionId);
}

public sealed class SessionCacheService(IMemoryCache cache) : ISessionCache
{
    private static readonly TimeSpan EntryLifetime = TimeSpan.FromDays(1);

    private static string SessionKey(long sessionId) => $"session:{sessionId}";
    private static string MessagesKey(long sessionId) => $"messages:{sessionId}";

    public Task<Session?> GetOrLoadSessionAsync(long sessionId, Func<Task<Session?>> loadFromDb) =>
        cache.GetOrCreateAsync(SessionKey(sessionId), async entry =>
        {
            entry.SlidingExpiration = EntryLifetime;
            return await loadFromDb();
        })!;

    public Task<List<Message>> GetOrLoadMessagesAsync(long sessionId, Func<Task<List<Message>>> loadFromDb) =>
        cache.GetOrCreateAsync(MessagesKey(sessionId), async entry =>
        {
            entry.SlidingExpiration = EntryLifetime;
            return await loadFromDb();
        })!;

    public void SetSession(Session session) =>
        cache.Set(SessionKey(session.Id), session, EntryLifetime);

    public void Invalidate(long sessionId)
    {
        cache.Remove(SessionKey(sessionId));
        cache.Remove(MessagesKey(sessionId));
    }
}
