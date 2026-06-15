# Phase 3 — RAG Query Pipeline

## Goal
A working `POST /sessions/{id}/messages` endpoint that embeds the user question, retrieves relevant chunks via SQL Server 2025 vector search, builds a prompt, and streams the LLM response token-by-token back to the client using SSE — all via Semantic Kernel + Ollama.

## Architecture

- **Services project** (`Document-Rag.Services`): `VectorSearchService`, `PromptBuilder`, and related logic
- **API project** (`Document-Rag.Api`): `SessionEndpoints` — thin handlers that call services and manage HTTP streaming

---

## Streaming: How It Works End-to-End

```
Ollama (llama3.1:8b)
  │  streams NDJSON lines: {"message":{"content":"The"},"done":false}
  │
Semantic Kernel OllamaApiClient
  │  wraps NDJSON in IAsyncEnumerable<StreamingChatMessageContent>
  │  yields one StreamingChatMessageContent per token chunk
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

## Tasks

### 3.1 — Note on caching

Caching (embedding cache + vector search result cache via `IDistributedCache`) is planned but implemented in **Phase 6**. In this phase the RAG pipeline calls Ollama and SQL Server directly on every request. This keeps Phase 3 focused and testable; caching is layered on top once the full pipeline is working end-to-end.

---

### 3.2 — Vector search service (in Services project)

Create `src/Backend/Document-Rag.Services/Services/VectorSearchService.cs`. Search runs in two steps:

1. **Semantic tag expansion** — run `VECTOR_DISTANCE` on `DocumentTags.TagEmbedding` vs. the query embedding. If any tags match closely enough (distance < `TagMatchThreshold`, default 0.3), collect their `DocumentId`s as a pre-filter set.
2. **Chunk similarity search** — run `VECTOR_DISTANCE` on `DocumentChunks`, scoped to the pre-filter set if one exists, otherwise global across all documents.

Tags act as a soft guide — if no tags match confidently, the search falls back to all documents automatically.

```csharp
public class VectorSearchService(AppDbContext db, IOptions<RagOptions> ragOptions)
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchAsync(float[] queryEmbedding)
    {
        var opts = ragOptions.Value;

        // Step 1: Semantic tag expansion
        var matchedDocIds = await GetTagMatchedDocumentIdsAsync(queryEmbedding, opts.TagMatchThreshold);

        // Step 2: Chunk search — scoped if tags matched, global otherwise
        return matchedDocIds.Count > 0
            ? await SearchChunksInDocumentsAsync(queryEmbedding, matchedDocIds, opts.TopK)
            : await SearchChunksGlobalAsync(queryEmbedding, opts.TopK);
    }

    private async Task<List<Guid>> GetTagMatchedDocumentIdsAsync(float[] queryEmbedding, float threshold)
    {
        // Use a keyless DTO to capture the computed Distance column — Document entity has no Distance property.
        // Raw SQL returns Id + Distance; we filter in-process after the query.
        var sql = $"""
            SELECT d.Id,
                CAST(VECTOR_DISTANCE('cosine', d.TagsEmbedding, CAST({queryEmbedding} AS VECTOR(768))) AS float) AS Distance
            FROM Documents d
            WHERE d.TagsEmbedding IS NOT NULL
            ORDER BY Distance ASC
            OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY
            """;

        return await db.Database
            .SqlQueryRaw<TagDistanceRow>(sql)
            .Where(r => r.Distance <= threshold)
            .Select(r => r.Id)
            .ToListAsync();
    }

    private async Task<IReadOnlyList<ChunkSearchResult>> SearchChunksInDocumentsAsync(
        float[] queryEmbedding, List<Guid> documentIds, int topK)
    {
        // Serialize GUIDs as a proper JSON array for OPENJSON — raw string.Join would produce unquoted values
        var json = System.Text.Json.JsonSerializer.Serialize(documentIds);

        return await db.Database
            .SqlQueryRaw<ChunkSearchResult>($"""
                SELECT TOP ({topK})
                    dc.Content,
                    d.FileName,
                    dc.ChunkIndex,
                    CAST(VECTOR_DISTANCE('cosine', dc.Embedding, CAST({queryEmbedding} AS VECTOR(768))) AS float) AS Distance
                FROM DocumentChunks dc
                JOIN Documents d ON d.Id = dc.DocumentId
                WHERE dc.DocumentId IN (SELECT CAST(value AS uniqueidentifier) FROM OPENJSON('{json}'))
                ORDER BY Distance ASC
                """)
            .ToListAsync();
    }

    private async Task<IReadOnlyList<ChunkSearchResult>> SearchChunksGlobalAsync(
        float[] queryEmbedding, int topK)
    {
        return await db.Database
            .SqlQueryRaw<ChunkSearchResult>($"""
                SELECT TOP ({topK})
                    dc.Content,
                    d.FileName,
                    dc.ChunkIndex,
                    CAST(VECTOR_DISTANCE('cosine', dc.Embedding, CAST({queryEmbedding} AS VECTOR(768))) AS float) AS Distance
                FROM DocumentChunks dc
                JOIN Documents d ON d.Id = dc.DocumentId
                ORDER BY Distance ASC
                """)
            .ToListAsync();
    }
}

// Keyless DTO for the tag-distance query — not tracked by EF
public record TagDistanceRow(Guid Id, float Distance);

// Result type used by both chunk search methods and the prompt builder
public record ChunkSearchResult(string Content, string FileName, int ChunkIndex, float Distance);
```

### 3.3 — Dynamic prompt builder (in Services project)

Create `src/Backend/Document-Rag.Services/Services/PromptBuilder.cs`. The prompt is constructed at runtime based on retrieval quality and conversation state. Four dynamic decisions are made every call:

1. **Relevance threshold filter** — chunks with `Distance > RelevanceThreshold` (default 0.5) are discarded before the prompt is built. Weak context confuses small models more than no context.
2. **No-context short-circuit** — if zero chunks survive the filter, skip the LLM entirely and return a canned response. This saves GPU time and avoids the model inventing an answer.
3. **Position-aware ordering** — chunks are sorted by distance ascending (most relevant first). Small models attend most to content early in the prompt; the "lost in the middle" effect means chunk 5 is largely ignored.
4. **Dynamic framing** — the system prompt adjusts based on average distance score and source count, so the model is told how confident it should be and whether to synthesise across documents.

```csharp
public class PromptBuilder(IOptions<RagOptions> ragOptions)
{
    // Chunks with distance above this are dropped — tunable in appsettings
    private float RelevanceThreshold => ragOptions.Value.RelevanceThreshold;   // default 0.5

    /// <summary>
    /// Returns null when no relevant chunks were found — caller short-circuits the LLM call.
    /// </summary>
    public ChatHistory? Build(
        IReadOnlyList<ChunkSearchResult> rawChunks,
        IReadOnlyList<Message> history,
        string userQuestion)
    {
        // 1. Filter by relevance threshold, keep ordering (already sorted ASC by distance)
        var chunks = rawChunks.Where(c => c.Distance <= RelevanceThreshold).ToList();

        // 2. No-context short-circuit — signal caller to skip LLM
        if (chunks.Count == 0) return null;

        var chat = new ChatHistory();

        // 3. System message — built dynamically
        chat.AddSystemMessage(BuildSystemMessage(chunks, history));

        // 4. Context block — most relevant chunk first (already ordered by Distance ASC)
        chat.AddSystemMessage(BuildContextBlock(chunks));

        // 5. Conversation history — last N turns (already limited by caller)
        foreach (var msg in history)
        {
            if (msg.Role == "user") chat.AddUserMessage(msg.Content);
            else chat.AddAssistantMessage(msg.Content);
        }

        // 6. Current question
        chat.AddUserMessage(userQuestion);

        return chat;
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
}
```

### 3.3a — No-context short-circuit

The null-check for `PromptBuilder.Build()` returning `null` is handled inline in the chat endpoint (task 3.4). See the full endpoint code there.

### 3.4 — Chat endpoint with SSE streaming (in API project)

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
    ITextEmbeddingGenerationService embeddingService,
    IChatCompletionService chatService,
    VectorSearchService vectorSearch,
    PromptBuilder promptBuilder,
    IOptions<RagOptions> ragOptions,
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
    var embedding = await embeddingService.GenerateEmbeddingAsync(request.Content);

    // 3. Vector search — top K chunks
    var chunks = await vectorSearch.SearchAsync(embedding.ToArray());

    // 4. Load last 10 messages for conversation history (excluding the one just saved)
    var history = await db.Messages
        .Where(m => m.SessionId == sessionId && m.Id != userMessage.Id)
        .OrderByDescending(m => m.CreatedAt)
        .Take(10)
        .OrderBy(m => m.CreatedAt)
        .ToListAsync();

    // 5. Build prompt — returns null when no relevant chunks survived the relevance threshold
    var chatHistory = promptBuilder.Build(chunks, history, request.Content);

    // 6. Set SSE headers
    response.Headers.ContentType = "text/event-stream";
    response.Headers.CacheControl = "no-cache";
    response.Headers.Connection = "keep-alive";

    // No-context short-circuit — skip the LLM entirely, save a canned response
    if (chatHistory is null)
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

    await foreach (var token in chatService.GetStreamingChatMessageContentsAsync(chatHistory))
    {
        if (string.IsNullOrEmpty(token.Content)) continue;

        fullResponse.Append(token.Content);

        var sseEvent = $"data: {JsonSerializer.Serialize(new { type = "token", content = token.Content })}\n\n";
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
        _ = GenerateSessionTitleAsync(session, request.Content, chatService, db);

    return Results.Empty;
});
```

### 3.5 — Auto-title generation (fire and forget)

This helper can live in either project. For simplicity, keep it in the endpoint file in the API project:

```csharp
private static async Task GenerateSessionTitleAsync(
    Session session,
    string firstQuestion,
    IChatCompletionService chatService,
    AppDbContext db)
{
    try
    {
        var titleChat = new ChatHistory();
        titleChat.AddSystemMessage(
            "Generate a concise 4-6 word title for a conversation that starts with the following question. " +
            "Return ONLY the title. No quotes, no punctuation at the end.");
        titleChat.AddUserMessage(firstQuestion);

        var result = await chatService.GetChatMessageContentAsync(titleChat);
        var title = result.Content?.Trim();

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

### 3.6 — Session creation endpoint (in API project)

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

### 3.7 — Get session messages endpoint (in API project)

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

## Register Services in ServiceCollectionExtensions

Add to `src/Backend/Document-Rag.Services/ServiceCollectionExtensions.cs`:

```csharp
// Services — Phase 3
services.AddScoped<VectorSearchService>();
services.AddScoped<PromptBuilder>();
```

Also add `TagDistanceRow` as a keyless entity in `AppDbContext.OnModelCreating` so `db.Database.SqlQueryRaw<TagDistanceRow>` works:

```csharp
modelBuilder.Entity<TagDistanceRow>().HasNoKey();
```

These are now available to any endpoint in the API project.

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

- [ ] `POST /sessions` creates a session with title "New Conversation"
- [ ] `POST /sessions/{id}/messages` with a question about an uploaded document streams tokens (test with `curl --no-buffer`)
- [ ] `SELECT * FROM Messages` shows both the user question and the fully assembled assistant answer
- [ ] Ask a follow-up in the same session — LLM uses prior conversation turns as context
- [ ] Ask something not in any document → response is "I don't have enough information..."
- [ ] Session title auto-updates from "New Conversation" after first exchange (check with `GET /sessions/{id}`)
- [ ] Streaming works — response appears incrementally, not all at once
