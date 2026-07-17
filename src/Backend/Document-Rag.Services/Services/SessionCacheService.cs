using Microsoft.Extensions.Caching.Memory;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Services;

public interface ISessionCache
{
    Task<Session?> GetOrLoadSessionAsync(long sessionId, Func<Task<Session?>> loadFromDb);
    Task<List<Message>> GetOrLoadMessagesAsync(long sessionId, Func<Task<List<Message>>> loadFromDb);
    void SetSession(Session session);
    void Invalidate(long sessionId);
}

public class SessionCacheService(IMemoryCache cache) : ISessionCache
{
    private static string SessionKey(long sessionId) => $"session:{sessionId}";
    private static string MessagesKey(long sessionId) => $"messages:{sessionId}";

    public Task<Session?> GetOrLoadSessionAsync(long sessionId, Func<Task<Session?>> loadFromDb) =>
        cache.GetOrCreateAsync(SessionKey(sessionId), _ => loadFromDb())!;

    public Task<List<Message>> GetOrLoadMessagesAsync(long sessionId, Func<Task<List<Message>>> loadFromDb) =>
        cache.GetOrCreateAsync(MessagesKey(sessionId), _ => loadFromDb())!;

    public void SetSession(Session session) => cache.Set(SessionKey(session.Id), session);

    public void Invalidate(long sessionId)
    {
        cache.Remove(SessionKey(sessionId));
        cache.Remove(MessagesKey(sessionId));
    }
}
