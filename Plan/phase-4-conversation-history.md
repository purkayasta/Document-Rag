# Phase 4 — Conversation History & Session Management

## Goal
Complete session management API so the frontend can show a ChatGPT-like sidebar of past conversations, switch between them, rename, and delete them. The data model and core message saving are already in place from Phases 1–3. This phase adds the remaining CRUD surface.

Everything below is pure CRUD over `Messages`/`Sessions` and is unaffected by the MAF/pgvector changes in earlier phases — the frontend and API surface only ever read `Messages`, never `Sessions.AgentThreadState` directly (that column is internal to the chat endpoint's RAG pipeline, Phase 3).

## Architecture

All endpoints in Phase 4 are pure CRUD with no complex business logic, so they all go in the API project. No new services needed in this phase.

Request and response shapes are **not** declared inline in the endpoint files. They live as records under `src/Backend/Document-Rag.Api/Dtos/Request/` and `Dtos/Response/`:

- Requests: `MessageRequest`, `RenameSessionRequest`
- Responses: `CreateSessionResponse`, `SessionListItemResponse`, `SessionDetailResponse`, `MessageResponse`, `RenameSessionResponse`

Endpoints project directly into these response records (EF Core constructor projection for the DB-backed queries), so the JSON contract is defined in one place instead of scattered anonymous objects.

---

## Sub-phases

Pure CRUD added to `SessionEndpoints.cs`, plus the cross-cutting behaviors that keep the sidebar correct.

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **4.1 Session list & read** | `GET /sessions`, `GET /sessions/{id}` | Phase 1, Phase 3 |
| **4.2 Rename & delete** | `PATCH /sessions/{id}`, `DELETE /sessions/{id}` | Phase 1 |
| **4.3 Cross-cutting behavior** | `UpdatedAt` maintenance, document-delete impact | 4.1, 4.2 |

---

## Sub-phase 4.1 — Session list & read

> **Delivers:** the two read endpoints the sidebar and chat view need. · **Depends on:** Phase 1 (schema) + Phase 3 (messages exist). · **Checkpoint:** list returns sessions newest-active-first with a preview; single returns the session + ordered messages.

### 4.1.1 — List all sessions (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`:

```
GET /sessions
```

```csharp
app.MapGet("/sessions", async (AppDbContext db) =>
{
    var sessions = await db.Sessions
        .OrderByDescending(s => s.UpdatedAt)
        .Select(s => new
        {
            s.Id,
            s.Title,
            s.CreatedAt,
            s.UpdatedAt,
            MessageCount = s.Messages.Count(),
            LastMessage = s.Messages
                .OrderByDescending(m => m.CreatedAt)
                .Where(m => m.Role == MessageRole.Assistant)
                .Select(m => m.Content.Substring(0, Math.Min(m.Content.Length, 80)))
                .FirstOrDefault()
        })
        .ToListAsync();

    return Results.Ok(sessions);
});
```

Ordered by `UpdatedAt DESC` — most recently active session appears at the top of the sidebar.

### 4.1.2 — Get single session with messages (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`:

```
GET /sessions/{sessionId}
```

```csharp
app.MapGet("/sessions/{sessionId:long}", async (long sessionId, AppDbContext db) =>
{
    var session = await db.Sessions
        .Include(s => s.Messages.OrderBy(m => m.CreatedAt))
        .FirstOrDefaultAsync(s => s.Id == sessionId);

    if (session is null) return Results.NotFound();

    return Results.Ok(new
    {
        session.Id,
        session.Title,
        session.CreatedAt,
        session.UpdatedAt,
        Messages = session.Messages.Select(m => new
        {
            m.Id,
            m.Role,
            m.Content,
            m.CreatedAt
        })
    });
});
```

---

## Sub-phase 4.2 — Rename & delete

> **Delivers:** the two mutation endpoints. · **Depends on:** Phase 1. · **Checkpoint:** rename validates + updates title; delete cascades messages.

### 4.2.1 — Rename a session (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`:

```
PATCH /sessions/{sessionId}
Body: { "title": "New Title" }
```

```csharp
app.MapPatch("/sessions/{sessionId:long}", async (
    long sessionId,
    RenameSessionRequest request,
    AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200)
        return Results.BadRequest("Title must be between 1 and 200 characters.");

    var session = await db.Sessions.FindAsync(sessionId);
    if (session is null) return Results.NotFound();

    session.Title = request.Title.Trim();
    await db.SaveChangesAsync();       // AppDbContext stamps UpdatedAt (session is now Modified)

    return Results.Ok(new RenameSessionResponse(session.Id, session.Title, session.UpdatedAt));
});
```

`RenameSessionRequest` / `RenameSessionResponse` live under `Dtos/` (see Architecture).

### 4.2.2 — Delete a session (in API project)

Add to `src/Backend/Document-Rag.Api/Endpoints/SessionEndpoints.cs`:

```
DELETE /sessions/{sessionId}
```

```csharp
app.MapDelete("/sessions/{sessionId:long}", async (long sessionId, AppDbContext db) =>
{
    var session = await db.Sessions.FindAsync(sessionId);
    if (session is null) return Results.NotFound();

    db.Sessions.Remove(session);    // cascade deletes all Messages via FK ON DELETE CASCADE
    await db.SaveChangesAsync();

    return Results.NoContent();
});
```

No document data is touched — deleting a session only removes the conversation turns. `Sessions.AgentThreadState` (Phase 3) is removed along with the row automatically — it's a plain column, not a separate resource to clean up.

---

## Sub-phase 4.3 — Cross-cutting behavior

> **Delivers:** the rules that keep the sidebar sorted and explain document-delete semantics. · **Depends on:** 4.1, 4.2. · **Checkpoint:** sending a message bumps `UpdatedAt`; deleting a document leaves conversations intact.

### 4.3.1 — Session UpdatedAt maintenance

`session.UpdatedAt` is maintained automatically by `AppDbContext` (Phase 1, 1.3.3) whenever the session row is in the `Modified` state at `SaveChangesAsync()`. The chat endpoint (Phase 3) only needs to mark the session modified (`db.Update(session)`) when a new message is added but no scalar on the session itself changed; the timestamp itself is never assigned by hand. This keeps the session list sorted correctly by activity.

### 4.3.2 — Document delete impact on conversations

When a document is deleted (Phase 2, sub-phase 2.5):
- All `DocumentChunks` are removed (cascade via FK)
- The document will not appear in future vector searches
- **All existing `Messages` are untouched** — they have no FK to documents
- Old conversation answers remain readable exactly as they were generated
- If a user asks the same question in an old session after the document is deleted, the answer will be "I don't have enough information..." — which is the correct behavior

---

## API Surface Summary

| Method | Path | Description |
|---|---|---|
| GET | /sessions | List all sessions (sidebar) |
| POST | /sessions | Create new empty session |
| GET | /sessions/{id} | Get session + all messages |
| PATCH | /sessions/{id} | Rename session |
| DELETE | /sessions/{id} | Delete session + all messages |
| GET | /sessions/{id}/messages | Messages only (lightweight) |
| POST | /sessions/{id}/messages | Send message — streams SSE response |
