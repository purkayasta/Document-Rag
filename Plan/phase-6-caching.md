# Phase 6 — Caching

## Goal
Layer `IDistributedCache` over the RAG pipeline to reduce GPU pressure and response latency. Two cache targets: embedding generation and vector search results. Implemented after the full pipeline is working end-to-end.

## Why last?
Caching is a correctness-neutral optimisation — the system produces the same answers with or without it. Implementing it last means it can be tested against a known-good baseline, and bugs in the pipeline are not masked by stale cached data during development.

## Architecture

Cache helpers and implementation updates live in **Services project**. All caching is transparent to the API project — it just calls services as before.

---

## Registration

`IDistributedCache` is already registered in `ServiceCollectionExtensions.AddApplicationServices()` (Phase 1) — in-memory implementation for now:
```csharp
services.AddDistributedMemoryCache();
```

To swap to Redis later in `ServiceCollectionExtensions`, replace that single line:
```csharp
services.AddStackExchangeRedisCache(opt =>
    opt.Configuration = configuration.GetConnectionString("Redis"));
```
Nothing else in the codebase changes — all code depends on `IDistributedCache`, not the concrete implementation.

---

## Shared cache helper (in Services project)

Create `src/Backend/Document-Rag.Services/Infrastructure/DistributedCacheExtensions.cs`. `IDistributedCache` works with raw `byte[]`. This extension keeps callers clean:

```csharp
namespace Document_Rag.Services.Infrastructure;

using Microsoft.Extensions.Caching.Distributed;
using System.Text.Json;

public static class DistributedCacheExtensions
{
    public static async Task<T?> GetAsync<T>(this IDistributedCache cache, string key)
    {
        var bytes = await cache.GetAsync(key);
        return bytes is null ? default : JsonSerializer.Deserialize<T>(bytes);
    }

    public static async Task SetAsync<T>(
        this IDistributedCache cache,
        string key,
        T value,
        DistributedCacheEntryOptions options)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        await cache.SetAsync(key, bytes, options);
    }
}
```

---

## Cache layer 1 — Embedding cache (in Services project)

Create `src/Backend/Document-Rag.Services/Infrastructure/EmbeddingCacheHelper.cs`.

**What:** The `float[]` embedding for a given piece of text.
**Why it's safe:** Embeddings are deterministic — the same text always produces the same vector from the same model.
**Expiry:** 1-hour absolute. Conservative; could be indefinite in practice.
**Key:** SHA-256 of the UTF-8 text bytes, prefixed with `emb:`.

```csharp
namespace Document_Rag.Services.Infrastructure;

using Microsoft.Extensions.Caching.Distributed;
using Microsoft.SemanticKernel.Embeddings;
using System.Security.Cryptography;
using System.Text;

public static class EmbeddingCacheHelper
{
    private static readonly DistributedCacheEntryOptions Expiry = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1)
    };

    public static async Task<float[]> GetOrGenerateAsync(
        IDistributedCache cache,
        ITextEmbeddingGenerationService embeddingService,
        string text)
    {
        var key = $"emb:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}";

        var cached = await cache.GetAsync<float[]>(key);
        if (cached is not null) return cached;

        var embedding = (await embeddingService.GenerateEmbeddingAsync(text)).ToArray();
        await cache.SetAsync(key, embedding, Expiry);
        return embedding;
    }
}
```

Replace the direct `embeddingService.GenerateEmbeddingAsync(...)` call in the Phase 3 chat endpoint with `EmbeddingCacheHelper.GetOrGenerateAsync(cache, embeddingService, question)`.

---

## Cache layer 2 — Vector search result cache (in Services project)

Create `src/Backend/Document-Rag.Services/Infrastructure/SearchCacheHelper.cs`.

**What:** The top-K chunk results for a given query embedding.
**Why it's safe:** Same embedding + same document set = same results.
**Expiry:** 5-minute sliding. Short enough to stay fresh; long enough to help with repeated questions.
**Invalidation:** When any document is uploaded or deleted the document set changes, so all search cache entries become stale. Use a version token to invalidate them all atomically without enumeration.

### Version token pattern

A single key `search_version` stores a monotonically increasing counter. Every search cache key includes the current version. When the document set changes, increment the version — all old search keys are now orphaned and expire naturally via their sliding window.

```csharp
namespace Document_Rag.Services.Infrastructure;

using Microsoft.Extensions.Caching.Distributed;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

public static class SearchCacheHelper
{
    private static readonly DistributedCacheEntryOptions SearchExpiry = new()
    {
        SlidingExpiration = TimeSpan.FromMinutes(5)
    };

    public static async Task<string> GetVersionAsync(IDistributedCache cache)
    {
        var bytes = await cache.GetAsync("search_version");
        return bytes is null ? "0" : Encoding.UTF8.GetString(bytes);
    }

    public static async Task InvalidateAsync(IDistributedCache cache)
    {
        var next = (long.Parse(await GetVersionAsync(cache)) + 1).ToString();
        await cache.SetAsync(
            "search_version",
            Encoding.UTF8.GetBytes(next),
            new DistributedCacheEntryOptions());   // no expiry — version key lives forever
    }

    public static string BuildKey(float[] embedding, string version)
    {
        var embBytes = MemoryMarshal.Cast<float, byte>(embedding.AsSpan()).ToArray();
        return $"search:{version}:{Convert.ToHexString(SHA256.HashData(embBytes))}";
    }
}
```

### Updated VectorSearchService (in Services project)

Update `src/Backend/Document-Rag.Services/Services/VectorSearchService.cs` to accept `IDistributedCache`:

```csharp
public class VectorSearchService(AppDbContext db, IDistributedCache cache, IOptions<RagOptions> ragOptions)
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchAsync(float[] queryEmbedding)
    {
        var version = await SearchCacheHelper.GetVersionAsync(cache);
        var key = SearchCacheHelper.BuildKey(queryEmbedding, version);

        var cached = await cache.GetAsync<IReadOnlyList<ChunkSearchResult>>(key);
        if (cached is not null) return cached;

        var results = /* existing SQL VECTOR_DISTANCE query from Phase 3 */;

        await cache.SetAsync(key, results, SearchExpiry);
        return results;
    }
}
```

### Invalidation call sites

Add `await SearchCacheHelper.InvalidateAsync(cache)` in two places:

1. **In Services project**: `DocumentIngestionService.IngestAsync()` — after the final `SaveChangesAsync()` (new document added)
2. **In API project**: Delete document endpoint — after `SaveChangesAsync()` (document removed)

---

## What is NOT cached

LLM responses are not cached. Each request includes the current conversation history, so even the same question asked twice has a different prompt on the second turn. Caching the answer would return responses that ignore the conversation context.

---

## Verify Phase 6 Complete

- [ ] `IDistributedCache` resolves from DI (`AddDistributedMemoryCache()` registered in Phase 1)
- [ ] Ask the same question twice — second response is noticeably faster (embedding + search served from cache)
- [ ] Upload a new document, then ask the same question — answer reflects the new document (cache was invalidated)
- [ ] Delete a document, then ask a question about it — answer is "I don't have enough information..." (cache was invalidated)
- [ ] Swapping `AddDistributedMemoryCache()` for `AddStackExchangeRedisCache(...)` requires no other code changes
