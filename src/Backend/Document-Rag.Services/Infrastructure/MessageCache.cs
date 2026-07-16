using Microsoft.Extensions.Caching.Memory;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Infrastructure;

public interface IMessageCache
{
    Task<List<Message>> GetOrLoadAsync(long sessionId, Func<Task<List<Message>>> loadFromDb);
    void Invalidate(long sessionId);
}

public class MessageCache(IMemoryCache cache) : IMessageCache
{
    private static string Key(long sessionId) => $"messages:{sessionId}";

    public Task<List<Message>> GetOrLoadAsync(long sessionId, Func<Task<List<Message>>> loadFromDb) =>
        cache.GetOrCreateAsync(Key(sessionId), _ => loadFromDb())!;

    public void Invalidate(long sessionId) => cache.Remove(Key(sessionId));
}
