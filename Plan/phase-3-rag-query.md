# Phase 3 — RAG Query Pipeline

## Goal
A working `POST /sessions/{id}/messages` endpoint that embeds the user question, retrieves relevant chunks via SQL Server 2025 vector search, builds a prompt, and streams the LLM response token-by-token back to the client using SSE — all via Microsoft.Extensions.AI + Ollama.

## Architecture

- **Services project** (`Document-Rag.Services`): `VectorSearchService`, `PromptBuilder`, and related logic
- **API project** (`Document-Rag.Api`): `SessionEndpoints` — thin handlers that call services and manage HTTP streaming

---

## Streaming: How It Works End-to-End

```
Ollama (phi4-mini)
  │  streams NDJSON lines: {"message":{"content":"The"},"done":false}
  │
OllamaSharp (IChatClient)
  │  wraps NDJSON in IAsyncEnumerable<ChatResponseUpdate>
  │  yields one ChatResponseUpdate per token chunk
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

The query pipeline, gated by a SQL-translation smoke test before any real code depends on it.

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **3.1 Prep & vector-query smoke test** | confirmed `EF.Functions.VectorDistance` SQL | Phase 1, Phase 2 (some embedded chunks) |
| **3.2 Vector search** | `VectorSearchService` (tag pre-filter + chunk search) | 3.1 |
| **3.3 Prompt builder** | `PromptBuilder` (filter, framing, no-context short-circuit) | 3.2 |
| **3.4 Chat SSE endpoint & auto-title** | `POST /sessions/{id}/messages` streaming + title helper | 3.2, 3.3 |
| **3.5 Session create & read** | `POST /sessions`, `GET /sessions/{id}/messages` | Phase 1 |
| **3.6 Service registration** | DI wiring | 3.2, 3.3 |

---

## Sub-phase 3.1 — Prep & vector-query smoke test

> **Delivers:** confidence that the vector LINQ translates to valid T-SQL. · **Depends on:** Phase 1 + a few embedded chunks from Phase 2. · **Checkpoint:** the probe prints `VECTOR_DISTANCE('cosine', …, @param)` and returns rows nearest-first.

### 3.1.1 — Note on caching

Caching (embedding cache + vector search result cache via `IDistributedCache`) is planned but implemented in **Phase 7**. In this phase the RAG pipeline calls Ollama and SQL Server directly on every request. This keeps Phase 3 focused and testable; caching is layered on top once the full pipeline is working end-to-end.

### 3.1.2 — Confirm the vector query SQL first (do this before anything else)

The single riskiest assumption in this phase is that `EF.Functions.VectorDistance` translates to valid T-SQL and that a `SqlVector<float>` binds as a parameter. Confirm it in isolation **before** building `PromptBuilder` and the SSE endpoint on top — otherwise a translation bug surfaces buried inside a streaming endpoint where it is far harder to diagnose.

**Option A — inspect the SQL without touching the DB** (`ToQueryString()`):
```csharp
var probe = new float[768];                       // any 768-length vector
var queryVector = new SqlVector<float>(probe);

var sql = db.DocumentChunks
    .Select(c => new
    {
        c.Content,
        Distance = EF.Functions.VectorDistance("cosine", c.Embedding, queryVector)
    })
    .OrderBy(r => r.Distance)
    .Take(5)
    .ToQueryString();

Console.WriteLine(sql);
```

**Option B — log every statement at runtime** by enabling EF query logging in `AddDbContext` (Development only):
```csharp
opt.UseSqlServer(connectionString, sqlOpts => sqlOpts.UseCompatibilityLevel(170))
   .LogTo(Console.WriteLine, LogLevel.Information)   // logs generated SQL
   .EnableSensitiveDataLogging();                    // also shows the bound @queryVector value — DEV ONLY
```

**What to confirm:**
- The query compiles — no `"could not be translated"` exception. If it throws, the installed EF Core 10 SQL Server provider may expose the function under a different name/signature (or need a feature flag) — fix it **here**, in a 10-line probe, before the rest of the phase depends on it.
- Generated SQL contains `VECTOR_DISTANCE('cosine', [c].[Embedding], @__queryVector_0)` plus `ORDER BY` and `TOP(5)` — and the vector rides as a **parameter**, not an inlined literal.
- Run it against a DB seeded with a few embedded chunks → rows come back ordered nearest-first (smallest distance). A quick way to seed: upload one document via the Phase 2 endpoint, then run the probe.

Once this one query is confirmed, the remaining Phase 3 work (tag pre-filter, prompt builder, SSE) is plain application code with no further DB-translation risk.

---

## Sub-phase 3.2 — Vector search

> **Delivers:** tag pre-filtered + global chunk similarity search. · **Depends on:** 3.1. · **Checkpoint:** `SearchAsync` returns top-K `ChunkSearchResult`s ordered by distance.

### 3.2.1 — Vector search service (in Services project)

Create `src/Backend/Document-Rag.Services/Services/VectorSearchService.cs`. Search runs in two steps:

1. **Semantic tag expansion** — compute cosine distance on `Documents.TagsEmbedding` vs. the query embedding. If any document's tag centroid matches closely enough (distance < `TagMatchThreshold`, default 0.3), collect those `DocumentId`s as a pre-filter set.
2. **Chunk similarity search** — compute cosine distance on `DocumentChunks`, scoped to the pre-filter set if one exists, otherwise global across all documents.

Tags act as a soft guide — if no tags match confidently, the search falls back to all documents automatically.

Both steps use EF Core 10's `EF.Functions.VectorDistance("cosine", a, b)` LINQ function over `SqlVector<float>` columns — fully parameterized, no raw SQL string interpolation. (The earlier `SqlQueryRaw` approach was unsafe: interpolating a `float[]`/`SqlVector` into a plain string does not parameterize and emits a broken literal.)

```csharp
using Microsoft.Data.SqlTypes;   // SqlVector<float>

public class VectorSearchService(AppDbContext db, IOptions<RagOptions> ragOptions)
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchAsync(SqlVector<float> queryVector)
    {
        var opts = ragOptions.Value;

        // Step 1: Semantic tag expansion — documents whose tag centroid is close to the query.
        // EF.Functions.VectorDistance translates to SQL VECTOR_DISTANCE; fully parameterized.
        var matchedDocIds = await db.Documents
            .Where(d => d.TagsEmbedding != null)
            .Select(d => new
            {
                d.Id,
                Distance = EF.Functions.VectorDistance("cosine", d.TagsEmbedding!, queryVector)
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
                EF.Functions.VectorDistance("cosine", c.Embedding, queryVector)))
            .OrderBy(r => r.Distance)
            .Take(opts.TopK)
            .ToListAsync();
    }
}

// Result type used by the search and the prompt builder.
// Distance is the cosine distance returned by EF.Functions.VectorDistance (double).
public record ChunkSearchResult(string Content, string FileName, int ChunkIndex, double Distance);
```

`EF.Functions.VectorDistance` returns `double`, so `ChunkSearchResult.Distance` is `double`. The `PromptBuilder` comparisons against the `float` thresholds (e.g. `RelevanceThreshold` 0.5f) still work — the float widens to double. No keyless DTO, no `OPENJSON`, no raw SQL.

---

## Sub-phase 3.3 — Prompt builder

> **Delivers:** dynamic prompt construction with relevance filtering, confidence framing, and the no-context short-circuit. · **Depends on:** 3.2 (consumes `ChunkSearchResult`). · **Checkpoint:** returns a `List<ChatMessage>`, or `null` when no chunk passes the relevance threshold.

### 3.3.1 — Dynamic prompt builder (in Services project)

Create `src/Backend/Document-Rag.Services/Services/PromptBuilder.cs`. The prompt is constructed at runtime based on retrieval quality and conversation state. Five dynamic decisions are made every call:

1. **Relevance threshold filter** — chunks with `Distance > RelevanceThreshold` (default 0.5) are discarded before the prompt is built. Weak context confuses small models more than no context.
2. **No-context short-circuit** — if zero chunks survive the filter, skip the LLM entirely and return a canned response. This saves GPU time and avoids the model inventing an answer.
3. **Position-aware ordering** — chunks are sorted by distance ascending (most relevant first). Small models attend most to content early in the prompt; the "lost in the middle" effect means chunk 5 is largely ignored.
4. **Dynamic framing** — the system prompt adjusts based on average distance score and source count, so the model is told how confident it should be and whether to synthesise across documents.
5. **History budget trim** — conversation history is trimmed **newest-first** to `MaxHistoryTokens` so the prompt can't overflow the model window. The system rules, the document chunks, and the current question are **never** trimmed — only the oldest history turns are dropped. See `KT/context-window.html` for the full rationale.

```csharp
public class PromptBuilder(IOptions<RagOptions> ragOptions)
{
    // Chunks with distance above this are dropped — tunable in appsettings
    private float RelevanceThreshold => ragOptions.Value.RelevanceThreshold;   // default 0.5

    /// <summary>
    /// Returns null when no relevant chunks were found — caller short-circuits the LLM call.
    /// </summary>
    public List<ChatMessage>? Build(
        IReadOnlyList<ChunkSearchResult> rawChunks,
        IReadOnlyList<Message> history,
        string userQuestion)
    {
        // 1. Filter by relevance threshold, keep ordering (already sorted ASC by distance)
        var chunks = rawChunks.Where(c => c.Distance <= RelevanceThreshold).ToList();

        // 2. No-context short-circuit — signal caller to skip LLM
        if (chunks.Count == 0) return null;

        var messages = new List<ChatMessage>();

        // 3. System message — built dynamically
        messages.Add(new ChatMessage(ChatRole.System, BuildSystemMessage(chunks, history)));

        // 4. Context block — most relevant chunk first (already ordered by Distance ASC)
        messages.Add(new ChatMessage(ChatRole.System, BuildContextBlock(chunks)));

        // 5. Conversation history — trimmed newest-first to the history token budget.
        //    System rules, chunks, and the current question (added above/below) are never trimmed.
        foreach (var msg in TrimToHistoryBudget(history, ragOptions.Value.MaxHistoryTokens))
        {
            messages.Add(new ChatMessage(
                msg.Role == "user" ? ChatRole.User : ChatRole.Assistant,
                msg.Content));
        }

        // 6. Current question
        messages.Add(new ChatMessage(ChatRole.User, userQuestion));

        return messages;
    }

    private string BuildSystemMessage(List<ChunkSearchResult> chunks, IReadOnlyList<Message> history)
    {
        var sourceNames = chunks.Select(c => c.FileName).Distinct().ToList();
        var avgDistance = chunks.Average(c => c.Distance);
        var isMultiSource = sourceNames.Count > 1;
        var isFollowUp = history.Count > 0;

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

        // Follow-up awareness
        var historyInstruction = isFollowUp
            ? "This is a follow-up question. Consider the conversation history, but ground your answer in the document context."
            : string.Empty;

        return $"""
            You are a precise document assistant. {synthesisInstruction}

            STRICT RULES — follow these exactly:
            1. Answer ONLY using information explicitly present in the provided document excerpts.
            2. Do NOT use any knowledge from your training data.
            3. After each factual claim, cite the source like this: [Source: filename].
            4. If the answer is not in the excerpts, respond exactly: "This information is not available in the uploaded documents."
            5. If only partial information is available, answer what you can and state what is missing.
            6. Never infer, extrapolate, or speculate beyond what is written.

            {confidenceFrame}
            {historyInstruction}
            """;
    }

    private static string BuildContextBlock(List<ChunkSearchResult> chunks)
    {
        var sb = new StringBuilder("Document excerpts (ordered by relevance, most relevant first):\n\n");
        foreach (var chunk in chunks)
        {
            // Include distance score so the model has a signal of evidence strength
            sb.AppendLine($"--- [{chunk.FileName}] (relevance: {1 - chunk.Distance:P0}) ---");
            sb.AppendLine(chunk.Content);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // Keep the most recent turns that fit within the history token budget (~4 chars/token).
    private static IReadOnlyList<Message> TrimToHistoryBudget(IReadOnlyList<Message> history, int maxTokens)
    {
        var kept = new List<Message>();
        var budget = maxTokens;
        for (var i = history.Count - 1; i >= 0; i--)   // newest first
        {
            var cost = history[i].Content.Length / 4;  // ~4 chars per token (English)
            if (budget - cost < 0) break;
            budget -= cost;
            kept.Add(history[i]);
        }
        kept.Reverse();                                // restore chronological order
        return kept;
    }
}
```

### 3.3.2 — No-context short-circuit

The null-check for `PromptBuilder.Build()` returning `null` is handled inline in the chat endpoint (sub-phase 3.4). See the full endpoint code there.

---

## Sub-phase 3.4 — Chat SSE endpoint & auto-title

> **Delivers:** the streaming chat endpoint that runs the full RAG pipeline (with context-window budgeting), plus fire-and-forget title generation. · **Depends on:** 3.2, 3.3. · **Checkpoint:** posting a message streams tokens via SSE and persists the assembled answer; a long conversation does not overflow the model window.

### 3.4.1 — Chat endpoint with SSE streaming (in API project)

Create `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`. The endpoint calls services from the Services project to handle the RAG pipeline, then streams the response.

```
POST /sessions/{sessionId}/messages
Content-Type: application/json
Body: { "content": "What does the report say about Q3 revenue?" }
```

```csharp
app.MapPost("/sessions/{sessionId:guid}/messages", async (
    Guid sessionId,
    MessageRequest request,
    AppDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IChatClient chatClient,
    VectorSearchService vectorSearch,
    PromptBuilder promptBuilder,
    IOptions<RagOptions> ragOptions,
    IOptions<OllamaOptions> ollamaOptions,
    HttpResponse response) =>
{
    var session = await db.Sessions.FindAsync(sessionId);
    if (session is null) return Results.NotFound();

    // 1. Save user message immediately
    var userMessage = new Message { SessionId = sessionId, Role = "user", Content = request.Content };
    db.Messages.Add(userMessage);
    session.UpdatedAt = DateTime.UtcNow;
    await db.SaveChangesAsync();

    // 2. Embed the question
    var embedding = await embeddingGenerator.GenerateEmbeddingVectorAsync(request.Content);
    var queryVector = new SqlVector<float>(embedding);

    // 3. Vector search — top K chunks
    var chunks = await vectorSearch.SearchAsync(queryVector);

    // 4. Load recent conversation history (excluding the one just saved), bounded to 50 turns.
    //    PromptBuilder trims this to the MaxHistoryTokens budget (newest-first) — see 3.4.3.
    //    Order by Id (v7 GUIDs are time-ordered) — stable even when CreatedAt timestamps tie.
    var history = await db.Messages
        .Where(m => m.SessionId == sessionId && m.Id != userMessage.Id)
        .OrderByDescending(m => m.Id)
        .Take(50)
        .OrderBy(m => m.Id)
        .ToListAsync();

    // 5. Build prompt — returns null when no relevant chunks survived the relevance threshold
    var messages = promptBuilder.Build(chunks, history, request.Content);

    // 6. Set SSE headers
    response.Headers.ContentType = "text/event-stream";
    response.Headers.CacheControl = "no-cache";
    response.Headers.Connection = "keep-alive";

    // No-context short-circuit — skip the LLM entirely, save a canned response
    if (messages is null)
    {
        var noContextMsg = new Message
        {
            SessionId = sessionId,
            Role = "assistant",
            Content = "I couldn't find relevant information in the uploaded documents to answer that question."
        };
        db.Messages.Add(noContextMsg);
        await db.SaveChangesAsync();

        var noContextEvent = $"data: {JsonSerializer.Serialize(new { type = "done", messageId = noContextMsg.Id, noContext = true })}\n\n";
        await response.WriteAsync(noContextEvent);
        await response.Body.FlushAsync();
        return Results.Empty;
    }

    var fullResponse = new StringBuilder();

    // Size the model window (num_ctx) and reserve output space. See 3.4.3 + KT/context-window.html.
    var chatOptions = new ChatOptions
    {
        MaxOutputTokens = ragOptions.Value.ReservedAnswerTokens,
        AdditionalProperties = new() { ["num_ctx"] = ollamaOptions.Value.NumCtx }
        // Confirm the num_ctx key/mechanism against the installed OllamaSharp / MEAI version.
    };

    await foreach (var update in chatClient.GetStreamingResponseAsync(messages, chatOptions))
    {
        if (string.IsNullOrEmpty(update.Text)) continue;

        fullResponse.Append(update.Text);

        var sseEvent = $"data: {JsonSerializer.Serialize(new { type = "token", content = update.Text })}\n\n";
        await response.WriteAsync(sseEvent);
        await response.Body.FlushAsync();
    }

    // 7. Save the complete assistant response
    var assistantMessage = new Message
    {
        SessionId = sessionId,
        Role = "assistant",
        Content = fullResponse.ToString()
    };
    db.Messages.Add(assistantMessage);
    await db.SaveChangesAsync();

    // 8. Send done event
    var doneEvent = $"data: {JsonSerializer.Serialize(new { type = "done", messageId = assistantMessage.Id })}\n\n";
    await response.WriteAsync(doneEvent);
    await response.Body.FlushAsync();

    // 9. Auto-generate session title if this was the first exchange
    if (session.Title == "New Conversation")
        _ = GenerateSessionTitleAsync(session, request.Content, chatClient, db);

    return Results.Empty;
});
```

### 3.4.2 — Auto-title generation (fire and forget)

This helper can live in either project. For simplicity, keep it in the endpoint file in the API project:

```csharp
private static async Task GenerateSessionTitleAsync(
    Session session,
    string firstQuestion,
    IChatClient chatClient,
    AppDbContext db)
{
    try
    {
        var titleMessages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "Generate a concise 4-6 word title for a conversation that starts with the following question. " +
                "Return ONLY the title. No quotes, no punctuation at the end."),
            new(ChatRole.User, firstQuestion)
        };

        var result = await chatClient.GetResponseAsync(titleMessages);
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

### 3.4.3 — Context-window budgeting (why the above won't overflow)

The endpoint and `PromptBuilder` together guarantee the prompt fits the model window and never silently loses its grounding:

- **`num_ctx` is set explicitly** (`OllamaOptions.NumCtx`, default 8192) on every chat call via `ChatOptions`. Ollama otherwise defaults to a small window (~2–4K) and **silently truncates the oldest tokens** — which would delete the system rules + document chunks first, defeating the anti-hallucination design with no error.
- **Answer space is reserved** (`RagOptions.ReservedAnswerTokens` → `MaxOutputTokens`), so generation isn't cut off.
- **History is trimmed newest-first** to `RagOptions.MaxHistoryTokens` inside `PromptBuilder`; the system rules, chunks, and current question are never trimmed.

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
app.MapGet("/sessions/{sessionId:guid}/messages", async (Guid sessionId, AppDbContext db) =>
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
services.AddScoped<PromptBuilder>();
```

No keyless entity is needed — the search runs through `EF.Functions.VectorDistance` over the mapped `DocumentChunk`/`Document` entities, projecting into the `ChunkSearchResult` record directly. These services are now available to any endpoint in the API project.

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

---

## Verify Phase 3 Complete

- [ ] **(3.1, first)** `EF.Functions.VectorDistance` translates to valid `VECTOR_DISTANCE('cosine', …)` SQL with the query vector as a bound parameter — confirmed via `ToQueryString()` per sub-phase 3.1, before the rest of the phase
- [ ] **(3.5)** `POST /sessions` creates a session with title "New Conversation"
- [ ] **(3.4)** `POST /sessions/{id}/messages` with a question about an uploaded document streams tokens (test with `curl --no-buffer`)
- [ ] **(3.4)** `SELECT * FROM Messages` shows both the user question and the fully assembled assistant answer
- [ ] **(3.4)** Ask a follow-up in the same session — LLM uses prior conversation turns as context
- [ ] **(3.3)** Ask something not in any document → response is "I don't have enough information..."
- [ ] **(3.4)** Session title auto-updates from "New Conversation" after first exchange (check with `GET /sessions/{id}`)
- [ ] **(3.4)** Streaming works — response appears incrementally, not all at once
- [ ] **(3.4)** A long conversation does not overflow the window — `num_ctx` is set per call and history is trimmed to `MaxHistoryTokens`; the system rules, chunks, and current question are always retained
