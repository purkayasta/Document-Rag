# Phase 7 — Caching

## Goal
Cache chat messages in memory so repeated reads of a session's conversation (message list, session
detail, and the history read on every chat turn) don't all hit Postgres. In-memory only — no Redis,
no distributed cache, no `IDistributedCache`. This is a single-process app; a process-local cache is
the simplest thing that works.

## Why last?
Caching is a correctness-neutral optimisation — the system produces the same answers with or without
it. Implementing it last means it can be tested against a known-good baseline, and bugs in the
pipeline are not masked by stale cached data during development.

## Scope

Only **messages** are cached. Not embeddings, not vector search results, not LLM responses as a
distinct cache target — LLM responses are cached simply by virtue of being persisted as assistant
`Message` rows through the same write path as any other message.

## Architecture

`IMemoryCache` (`Microsoft.Extensions.Caching.Memory`, part of the shared framework — no new package)
registered once via `services.AddMemoryCache()` in `ServiceCollectionExtensions.AddApplicationServices()`.

A single small abstraction wraps it — `Document-Rag.Services/Infrastructure/MessageCache.cs`:

```csharp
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
```

Registered as a singleton (it wraps a singleton `IMemoryCache`):
```csharp
services.AddMemoryCache();
services.AddSingleton<IMessageCache, MessageCache>();
```

All caching logic lives in `SessionService` — the one place that reads/writes messages. Callers
(`ChatService`, `SessionEndpoints`) never touch `IMessageCache` directly; they only call
`ISessionService`. This is the decoupling: swapping or removing the cache later means touching one
class.

## Read path

`SessionService.GetMessagesAsync(sessionId)` (used by `GET /sessions/{id}/messages`,
`GetSessionWithMessagesAsync`, and `ChatService`'s conversation-history read) asks
`IMessageCache.GetOrLoadAsync` for the session's message list. Cache hit → returned directly, no DB
call. Cache miss → the provided delegate queries Postgres (`db.Messages.Where(...).OrderBy(...)`),
the result is cached, and returned.

## Write path

`SessionService.AddMessageAsync(sessionId, role, content)` is the single write path for every message
— user questions, canned no-context replies, and streamed LLM answers all go through it (`ChatService`
no longer touches `db.Messages` directly, removing the duplicate query/write logic it used to have).

1. Load (or load-and-cache) the session's cached message list.
2. Construct the new `Message` and append it to the cached list — **cache updated first**.
3. `db.Messages.Add(message)`, then `SaveChangesAsync()`.

Because the same `Message` object instance is both appended to the cache and passed to EF, the
DB-assigned `Id` and `CreatedAt`/`UpdatedAt` (stamped by `AppDbContext.SaveChanges`) land on the exact
object already sitting in the cache — no re-fetch, no second cache write, no risk of the two drifting
apart.

## Invalidation

Only one case invalidates: `DeleteSessionAsync` calls `messageCache.Invalidate(sessionId)` after the
session (and its cascade-deleted messages) are removed from Postgres. Renaming a session doesn't touch
the message cache. There is no version-token or cross-session invalidation — each session's cache
entry is independent.

## What is NOT cached

- **Embeddings** — every chat turn still calls Ollama directly to embed the question; not a
  repeated-call pattern worth caching here.
- **Vector search results** — same reasoning; results depend on the full document set, and this app's
  document set changes often enough that caching them isn't worth the invalidation complexity.
- **LLM responses as a distinct cache** — there's no "answer cache" keyed by question. Each response is
  simply the assistant `Message` produced by a turn, persisted (and thus cached) through the same
  `AddMessageAsync` path as everything else. Re-asking the same question re-runs the full RAG pipeline,
  because conversation history differs turn to turn anyway.

## Known simplification

`List<Message>` mutation in `AddMessageAsync` is not thread-safe under concurrent writes to the *same*
session (e.g. two requests racing on one conversation). Not addressed here — add a per-session lock in
`SessionService` if that becomes a real scenario.
