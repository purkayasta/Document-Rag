# Phase 3 — RAG Query Pipeline

## Goal
A working `POST /sessions/{id}/messages` endpoint that embeds the user question, retrieves relevant chunks via pgvector similarity search, builds per-turn context, and streams the response token-by-token back to the client using SSE — via Microsoft.Extensions.AI + Microsoft Agent Framework (MAF) + Ollama.

## Architecture

- **Services project** (`Document-Rag.Services`): `VectorSearchService`, `PromptBuilder`, and related logic
- **API project** (`Document-Rag.Api`): `SessionEndpoints` — thin handlers that call services and manage HTTP streaming

---

## Streaming: How It Works End-to-End

```
Ollama (phi4-mini)
  │  streams NDJSON lines: {"message":{"content":"The"},"done":false}
  │
OllamaChatClient (IChatClient)
  │  wraps NDJSON in IAsyncEnumerable<ChatResponseUpdate>
  │
MAF ChatClientAgent (wraps the same IChatClient)
  │  yields IAsyncEnumerable<AgentRunResponseUpdate> from RunStreamingAsync(...)
  │  AgentThread accumulates the turn into conversation state
  │
.NET Minimal API endpoint
  │  sets Content-Type: text/event-stream
  │  writes each token as an SSE event:  data: {"type":"token","content":"The"}\n\n
  │  flushes after each write
  │
React Frontend (fetch + ReadableStream)
  │  reads events as they arrive, appends tokens to the message bubble in real-time
```

No polling, no full-response wait. The user sees the answer build word-by-word.

---

## Sub-phases

The query pipeline, gated by smoke tests before any real code depends on the two riskiest assumptions: pgvector's LINQ translation, and how MAF's `AgentThread` actually behaves.

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **3.1 Prep & smoke tests** | confirmed pgvector `CosineDistance` SQL + confirmed `AgentThread` persistence/context mechanics | Phase 1, Phase 2 (some embedded chunks) |
| **3.2 Vector search** | `VectorSearchService` (tag pre-filter + chunk search) | 3.1 |
| **3.3 Prompt builder** | `PromptBuilder` (filter, framing, no-context short-circuit, static instructions) | 3.2 |
| **3.4 Chat SSE endpoint & auto-title** | `POST /sessions/{id}/messages` streaming via MAF + title helper | 3.2, 3.3 |
| **3.5 Session create & read** | `POST /sessions`, `GET /sessions/{id}/messages` | Phase 1 |
| **3.6 Service registration** | DI wiring | 3.2, 3.3 |

---

## Sub-phase 3.1 — Prep & smoke tests

> **Delivers:** confidence that (a) the vector LINQ translates to valid SQL and (b) MAF's `AgentThread` behaves the way the rest of this phase assumes. · **Depends on:** Phase 1 + a few embedded chunks from Phase 2. · **Checkpoint:** both smoke tests pass before `VectorSearchService`, `PromptBuilder`, or the SSE endpoint are built on top of them.

### 3.1.1 — Note on caching

Caching (embedding cache + vector search result cache via `IDistributedCache`) is planned but implemented in **Phase 7**. In this phase the RAG pipeline calls Ollama and Postgres directly on every request. This keeps Phase 3 focused and testable; caching is layered on top once the full pipeline is working end-to-end.

### 3.1.2 — Confirm the vector query SQL first

The riskiest assumption is that `Pgvector.EntityFrameworkCore`'s `.CosineDistance()` translates to valid SQL using pgvector's `<=>` operator, and that a `Pgvector.Vector` binds as a parameter. Confirm it in isolation **before** building `VectorSearchService` on top — otherwise a translation bug surfaces buried inside a streaming endpoint where it is far harder to diagnose.

```csharp
var probe = new Vector(new float[768]);   // any 768-length vector

var sql = db.DocumentChunks
    .Select(c => new
    {
        c.Content,
        Distance = c.Embedding.CosineDistance(probe)
    })
    .OrderBy(r => r.Distance)
    .Take(5)
    .ToQueryString();

Console.WriteLine(sql);
```

**What to confirm:**
- The query compiles — no `"could not be translated"` exception.
- Generated SQL contains `[c].[Embedding] <=> @__probe_0` (or equivalent) plus `ORDER BY` and `LIMIT 5` — and the vector rides as a **parameter**, not an inlined literal.
- Run it against a DB seeded with a few embedded chunks (upload one document via the Phase 2 endpoint) → rows come back ordered nearest-first (smallest distance).
- Confirm the HNSW index (`IX_DocumentChunks_Embedding`, Phase 1) is actually used — `EXPLAIN ANALYZE` the equivalent raw SQL and look for `Index Scan using ix_documentchunks_embedding` rather than a sequential scan.

### 3.1.3 — Confirm MAF `AgentThread` persistence mechanics

The second risky assumption: that a MAF `AgentThread` can be serialized after a turn, stored in `Sessions.AgentThreadState` (jsonb), and deserialized back into a working thread on the next request — and that per-turn RAG context (the confidence framing + retrieved chunks, which change every turn) can be supplied **without** being baked permanently into the thread's persisted history, where it would silently accumulate and eventually blow the context window with stale, previously-retrieved chunks.

Before building sub-phase 3.4 on top of this, write a throwaway console probe:
1. Create an agent (`chatClient.CreateAIAgent(instructions: "...")`), get a new thread, run one turn with some extra per-call context (however the installed MAF version exposes it — e.g. an additional `ChatMessage` passed alongside the user message, or a dedicated options parameter).
2. Serialize the thread, print the JSON, deserialize it into a new `AgentThread`, run a second turn.
3. Inspect what actually reached the model on turn 2: did the per-call context from turn 1 reappear? If MAF persists everything passed into `RunStreamingAsync` verbatim, then passing chunks as an extra message will leak turn 1's retrieved chunks into turn 2's history, growing unbounded turn over turn.

**Two possible outcomes, and what to do for each:**
- **MAF treats per-call extra context as ephemeral** (not written into the persisted thread, only used for that one generation) — this is the desired behavior; proceed with 3.2–3.4 as designed below.
- **MAF persists everything verbatim** — do not fight the framework. Fall back to reconstructing a fresh `AgentThread` each turn from the `Messages` table (same source of truth as before), passing only the plain prior user/assistant turns into it, and treat `Sessions.AgentThreadState` as unused (remove the column). The RAG context is still injected per-turn as before; you lose only the "framework replays history for you" convenience, not the streaming/middleware benefits of `ChatClientAgent`.

Document which outcome applies once confirmed — this determines whether 3.4's endpoint reads `Sessions.AgentThreadState` at all.

---

## Sub-phase 3.2 — Vector search

> **Delivers:** tag pre-filtered + global chunk similarity search over pgvector. · **Depends on:** 3.1. · **Checkpoint:** `SearchAsync` returns top-K `ChunkSearchResult`s ordered by distance.

### 3.2.1 — Vector search service (in Services project)

Create `src/Backend/Document-Rag.Services/Services/VectorSearchService.cs`. Search runs in two steps:

1. **Semantic tag expansion** — compute cosine distance on `Documents.TagsEmbedding` vs. the query embedding. If any document's tag centroid matches closely enough (distance < `TagMatchThreshold`, default 0.3), collect those `DocumentId`s as a pre-filter set.
2. **Chunk similarity search** — compute cosine distance on `DocumentChunks`, scoped to the pre-filter set if one exists, otherwise global across all documents.

Tags act as a soft guide — if no tags match confidently, the search falls back to all documents automatically.

Both steps use `Pgvector.EntityFrameworkCore`'s `.CosineDistance()` LINQ extension over `Vector` columns — fully parameterized, no raw SQL string interpolation, translated to pgvector's `<=>` operator and able to use the HNSW indexes from Phase 1.

```csharp
using Pgvector;
using Pgvector.EntityFrameworkCore;

public class VectorSearchService(AppDbContext db, IOptions<RagOptions> ragOptions)
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchAsync(Vector queryVector)
    {
        var opts = ragOptions.Value;

        // Step 1: Semantic tag expansion — documents whose tag centroid is close to the query.
        var matchedDocIds = await db.Documents
            .Where(d => d.TagsEmbedding != null)
            .Select(d => new
            {
                d.Id,
                Distance = d.TagsEmbedding!.CosineDistance(queryVector)
            })
            .Where(x => x.Distance <= opts.TagMatchThreshold)
            .OrderBy(x => x.Distance)
            .Take(10)
            .Select(x => x.Id)
            .ToListAsync();

        // Step 2: Chunk similarity search — scoped to matched docs if any, else global
        var query = db.DocumentChunks.AsQueryable();
        if (matchedDocIds.Count > 0)
            query = query.Where(c => matchedDocIds.Contains(c.DocumentId));

        return await query
            .Select(c => new ChunkSearchResult(
                c.Content,
                c.Document.FileName,
                c.ChunkIndex,
                c.Embedding.CosineDistance(queryVector)))
            .OrderBy(r => r.Distance)
            .Take(opts.TopK)
            .ToListAsync();
    }
}

// Result type used by the search and the prompt builder.
// Distance is the cosine distance returned by CosineDistance() (double).
public record ChunkSearchResult(string Content, string FileName, int ChunkIndex, double Distance);
```

`.CosineDistance()` returns `double`, so `ChunkSearchResult.Distance` is `double`. The `PromptBuilder` comparisons against the `float` thresholds (e.g. `RelevanceThreshold` 0.5f) still work — the float widens to double. No keyless DTO, no raw SQL.

---

## Sub-phase 3.3 — Prompt builder

> **Delivers:** static agent instructions + dynamic per-turn context construction, with relevance filtering, confidence framing, and the no-context short-circuit. · **Depends on:** 3.2 (consumes `ChunkSearchResult`). · **Checkpoint:** returns a per-turn context string, or `null` when no chunk passes the relevance threshold.

MAF's `ChatClientAgent` is created once (Phase 1, DI) with a fixed `instructions` string — the hard, never-changing anti-hallucination rules. Everything that varies turn-to-turn (which chunks were retrieved, how confident the retrieval was, how many distinct sources) can't live in those static instructions — it has to travel with each individual `RunStreamingAsync` call. `PromptBuilder` is split accordingly:

1. **`StaticInstructions`** — the constant rules the agent is created with once (Phase 1's `ServiceCollectionExtensions`): mandatory citation format, "don't use training data," how to handle multi-source synthesis, etc.
2. **`BuildTurnContext(chunks)`** — built fresh every request from that request's retrieved chunks: relevance filtering, confidence framing, the context block itself. Returns `null` when nothing survives the relevance filter, which the endpoint (3.4) uses to short-circuit before calling the agent at all.

Five dynamic decisions are still made every call, same as before:

1. **Relevance threshold filter** — chunks with `Distance > RelevanceThreshold` (default 0.5) are discarded before the prompt is built. Weak context confuses small models more than no context.
2. **No-context short-circuit** — if zero chunks survive the filter, skip the agent entirely and return a canned response. This saves GPU time and avoids the model inventing an answer.
3. **Position-aware ordering** — chunks are sorted by distance ascending (most relevant first). Small models attend most to content early in the prompt; the "lost in the middle" effect means chunk 5 is largely ignored.
4. **Dynamic framing** — the per-turn context adjusts based on average distance score and source count, so the model is told how confident it should be and whether to synthesise across documents.
5. **History budget** — handled by `AgentThread` itself (Phase 3.1/3.4) rather than manual trimming, **if** the 3.1.3 smoke test confirms MAF manages this; otherwise the existing newest-first trim against `Messages` (see `KT/context-window.html`) still applies exactly as before, just feeding a freshly-reconstructed thread instead of a raw `ChatMessage` list.

```csharp
public class PromptBuilder(IOptions<RagOptions> ragOptions)
{
    // The agent's fixed system instructions — passed once to CreateAIAgent (Phase 1 DI). Never changes per-turn.
    public const string StaticInstructions = """
        You are a precise document assistant.

        STRICT RULES — follow these exactly:
        1. Answer ONLY using information explicitly present in the provided document excerpts for this turn.
        2. Do NOT use any knowledge from your training data.
        3. After each factual claim, cite the source like this: [Source: filename].
        4. If the answer is not in the excerpts, respond exactly: "This information is not available in the uploaded documents."
        5. If only partial information is available, answer what you can and state what is missing.
        6. Never infer, extrapolate, or speculate beyond what is written.
        """;

    // Chunks with distance above this are dropped — tunable in appsettings
    private float RelevanceThreshold => ragOptions.Value.RelevanceThreshold;   // default 0.5

    /// <summary>
    /// Returns null when no relevant chunks were found — caller short-circuits the agent call.
    /// Otherwise returns the per-turn context block to send alongside the user's question.
    /// </summary>
    public string? BuildTurnContext(IReadOnlyList<ChunkSearchResult> rawChunks)
    {
        // 1. Filter by relevance threshold, keep ordering (already sorted ASC by distance)
        var chunks = rawChunks.Where(c => c.Distance <= RelevanceThreshold).ToList();

        // 2. No-context short-circuit — signal caller to skip the agent
        if (chunks.Count == 0) return null;

        var sourceNames = chunks.Select(c => c.FileName).Distinct().ToList();
        var avgDistance = chunks.Average(c => c.Distance);
        var isMultiSource = sourceNames.Count > 1;

        // Dynamic confidence framing based on average retrieval distance
        var confidenceFrame = avgDistance switch
        {
            <= 0.2 => "The following document excerpts directly answer the question.",
            <= 0.35 => "The following document excerpts are relevant to the question.",
            _ => "The following document excerpts may be loosely related. Answer cautiously."
        };

        // Dynamic synthesis instruction based on source count
        var synthesisInstruction = isMultiSource
            ? $"Synthesise information across these documents: {string.Join(", ", sourceNames)}."
            : $"Answer based on: {sourceNames[0]}.";

        var sb = new StringBuilder();
        sb.AppendLine(confidenceFrame);
        sb.AppendLine(synthesisInstruction);
        sb.AppendLine();
        sb.AppendLine("Document excerpts (ordered by relevance, most relevant first):");
        sb.AppendLine();
        foreach (var chunk in chunks)
        {
            sb.AppendLine($"--- [{chunk.FileName}] (relevance: {1 - chunk.Distance:P0}) ---");
            sb.AppendLine(chunk.Content);
            sb.AppendLine();
        }

        return sb.ToString();
    }
}
```

### 3.3.2 — No-context short-circuit

The null-check for `PromptBuilder.BuildTurnContext()` returning `null` is handled inline in the chat endpoint (sub-phase 3.4). See the full endpoint code there.

---

## Sub-phase 3.4 — Chat SSE endpoint & auto-title

> **Delivers:** the streaming chat endpoint that runs the full RAG pipeline through MAF, plus fire-and-forget title generation. · **Depends on:** 3.2, 3.3. · **Checkpoint:** posting a message streams tokens via SSE and persists the assembled answer; a long conversation does not overflow the model window.

### 3.4.1 — Chat endpoint with SSE streaming (in API project)

Create `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`. The endpoint calls services from the Services project to handle the RAG pipeline, then streams the response through the MAF agent.

```
POST /sessions/{sessionId}/messages
Content-Type: application/json
Body: { "content": "What does the report say about Q3 revenue?" }
```

```csharp
app.MapPost("/sessions/{sessionId:long}/messages", async (
    long sessionId,
    MessageRequest request,
    AppDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    AIAgent agent,
    VectorSearchService vectorSearch,
    PromptBuilder promptBuilder,
    IOptions<OllamaOptions> ollamaOptions,
    HttpResponse response) =>
{
    var session = await db.Sessions.FindAsync(sessionId);
    if (session is null) return Results.NotFound();

    // 1. Save user message immediately
    var userMessage = new Message { SessionId = sessionId, Role = MessageRole.User, Content = request.Content };
    db.Messages.Add(userMessage);
    db.Update(session);                 // mark modified so AppDbContext bumps session.UpdatedAt automatically
    await db.SaveChangesAsync();

    // 2. Embed the question
    var embedding = await embeddingGenerator.GenerateEmbeddingVectorAsync(request.Content);
    var queryVector = new Vector(embedding.ToArray());

    // 3. Vector search — top K chunks
    var chunks = await vectorSearch.SearchAsync(queryVector);

    // 4. Build this turn's dynamic context — null when no chunk passed the relevance threshold
    var turnContext = promptBuilder.BuildTurnContext(chunks);

    // 5. Set SSE headers
    response.Headers.ContentType = "text/event-stream";
    response.Headers.CacheControl = "no-cache";
    response.Headers.Connection = "keep-alive";

    // No-context short-circuit — skip the agent entirely, save a canned response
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

        var noContextEvent = $"data: {JsonSerializer.Serialize(new { type = "done", messageId = noContextMsg.Id, noContext = true })}\n\n";
        await response.WriteAsync(noContextEvent);
        await response.Body.FlushAsync();
        return Results.Empty;
    }

    // 6. Restore this session's AgentThread (or start a new one) — see 3.1.3 for what "restore" means
    //    if the smoke test found MAF persists per-call context verbatim into thread history.
    var thread = session.AgentThreadState is null
        ? agent.GetNewThread()
        : agent.DeserializeThread(JsonSerializer.Deserialize<JsonElement>(session.AgentThreadState));

    var fullResponse = new StringBuilder();

    // Size the model window (num_ctx) and reserve output space — same rationale as before (see 3.4.3 + KT/context-window.html).
    var runOptions = new ChatClientAgentRunOptions
    {
        ChatOptions = new ChatOptions
        {
            MaxOutputTokens = ragOptions.Value.ReservedAnswerTokens,
            AdditionalProperties = new() { ["num_ctx"] = ollamaOptions.Value.NumCtx }
        }
    };
    // Confirm ChatClientAgentRunOptions' exact shape (and how to attach per-call extra context,
    // per 3.1.3) against the installed Microsoft.Agents.AI version.

    var turnInput = $"{turnContext}\n\nQuestion: {request.Content}";

    await foreach (var update in agent.RunStreamingAsync(turnInput, thread, runOptions))
    {
        if (string.IsNullOrEmpty(update.Text)) continue;

        fullResponse.Append(update.Text);

        var sseEvent = $"data: {JsonSerializer.Serialize(new { type = "token", content = update.Text })}\n\n";
        await response.WriteAsync(sseEvent);
        await response.Body.FlushAsync();
    }

    // 7. Save the complete assistant response + the updated thread state
    var assistantMessage = new Message
    {
        SessionId = sessionId,
        Role = MessageRole.Assistant,
        Content = fullResponse.ToString()
    };
    db.Messages.Add(assistantMessage);
    session.AgentThreadState = JsonSerializer.Serialize(thread.Serialize());
    await db.SaveChangesAsync();

    // 8. Send done event
    var doneEvent = $"data: {JsonSerializer.Serialize(new { type = "done", messageId = assistantMessage.Id })}\n\n";
    await response.WriteAsync(doneEvent);
    await response.Body.FlushAsync();

    // 9. Auto-generate session title if this was the first exchange
    if (session.Title == "New Conversation")
        _ = GenerateSessionTitleAsync(session, request.Content, agent, db);

    return Results.Empty;
});
```

> **If 3.1.3's smoke test found that MAF persists per-call context verbatim:** don't use `session.AgentThreadState` at all — drop steps that read/write it, and instead build `thread` fresh each turn from `Messages` (same reconstruction the original design used), passing only plain prior user/assistant turns. The rest of the endpoint (vector search, `turnContext`, streaming, SSE) is unchanged either way.

### 3.4.2 — Auto-title generation (fire and forget)

This helper can live in either project. For simplicity, keep it in the endpoint file in the API project. Title generation is a one-shot call, so it goes through the plain `IChatClient` behind the agent rather than a new thread:

```csharp
private static async Task GenerateSessionTitleAsync(
    Session session,
    string firstQuestion,
    AIAgent agent,
    AppDbContext db)
{
    try
    {
        var titleThread = agent.GetNewThread();
        var result = await agent.RunAsync(
            "Generate a concise 4-6 word title for a conversation that starts with the following question. " +
            "Return ONLY the title. No quotes, no punctuation at the end.\n\n" + firstQuestion,
            titleThread);

        var title = result.Text?.Trim();

        if (!string.IsNullOrWhiteSpace(title))
        {
            session.Title = title[..Math.Min(title.Length, 100)];
            await db.SaveChangesAsync();
        }
    }
    catch
    {
        // Non-critical — title stays as "New Conversation" if this fails
    }
}
```

Using a throwaway thread (not the session's) keeps this one-off request from polluting the conversation's own history — `RunAsync` here just needs the agent's chat capability, not conversation continuity.

### 3.4.3 — Context-window budgeting (why the above won't overflow)

The endpoint and `PromptBuilder` together guarantee the prompt fits the model window and never silently loses its grounding:

- **`num_ctx` is set explicitly** (`OllamaOptions.NumCtx`, default 8192) on every agent run via `ChatOptions`. Ollama otherwise defaults to a small window (~2–4K) and **silently truncates the oldest tokens** — which would delete the system rules + document chunks first, defeating the anti-hallucination design with no error.
- **Answer space is reserved** (`RagOptions.ReservedAnswerTokens` → `MaxOutputTokens`), so generation isn't cut off.
- **History budget** — if `AgentThread` doesn't manage this itself (confirmed in 3.1.3), the original newest-first trim to `RagOptions.MaxHistoryTokens` still applies; the system rules, chunks, and current question are never trimmed.

Budget sanity at `num_ctx = 8192`: ~300 (rules) + ~2,700 (5 chunks) + ~60 (question) + 1,024 (reserved answer) ≈ 4,100, leaving ~3,500 for history — exactly `MaxHistoryTokens`. Re-tune all three per deployment; the per-system recommendations (4 GB GPU → CPU-only → hosted) are in `KT/context-window.html`.

---

## Sub-phase 3.5 — Session create & read

> **Delivers:** the endpoints the frontend needs to start and load a conversation. · **Depends on:** Phase 1. · **Checkpoint:** can create a session and fetch its messages.

### 3.5.1 — Session creation endpoint (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`:

```
POST /sessions
```

```csharp
app.MapPost("/sessions", async (AppDbContext db) =>
{
    var session = new Session();
    db.Sessions.Add(session);
    await db.SaveChangesAsync();

    return Results.Created($"/sessions/{session.Id}", new
    {
        session.Id,
        session.Title,
        session.CreatedAt
    });
});
```

### 3.5.2 — Get session messages endpoint (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`:

```
GET /sessions/{sessionId}/messages
```

```csharp
app.MapGet("/sessions/{sessionId:long}/messages", async (long sessionId, AppDbContext db) =>
{
    var exists = await db.Sessions.AnyAsync(s => s.Id == sessionId);
    if (!exists) return Results.NotFound();

    var messages = await db.Messages
        .Where(m => m.SessionId == sessionId)
        .OrderBy(m => m.CreatedAt)
        .Select(m => new { m.Id, m.Role, m.Content, m.CreatedAt })
        .ToListAsync();

    return Results.Ok(messages);
});
```

---

## Sub-phase 3.6 — Service registration

> **Delivers:** DI wiring for the search and prompt services. · **Depends on:** 3.2, 3.3. · **Checkpoint:** the chat endpoint resolves all its dependencies.

### 3.6.1 — Register services in ServiceCollectionExtensions

Add to `src/Backend/Document-Rag.Services/ServiceCollectionExtensions.cs`:

```csharp
// Services — Phase 3
services.AddScoped<VectorSearchService>();
services.AddSingleton<PromptBuilder>();   // stateless; StaticInstructions is also read at agent-creation time in Phase 1
```

`AIAgent` itself was already registered in Phase 1 (`services.AddSingleton<AIAgent>(...)`, built from `PromptBuilder.StaticInstructions`) — no keyless entity is needed for search; it runs through `.CosineDistance()` over the mapped `DocumentChunk`/`Document` entities, projecting into the `ChunkSearchResult` record directly.

---

## SSE Event Format

All events follow this structure:

```
data: {"type":"token","content":"The "}\n\n
data: {"type":"token","content":"revenue "}\n\n
data: {"type":"token","content":"increased "}\n\n
data: {"type":"done","messageId":"019675ab-..."}\n\n
```

The frontend accumulates `token` events into the current message bubble and resolves the `done` event to mark the message complete and store its ID.
