# Phase 6 — LogStreaming

## Goal
Structured application logging across the whole backend, persisted to rolling **log files**, and **streamed live** to a dedicated `/logs` page in the frontend.

Flow: `ILogger<T>` (DI) → Serilog → **rolling file sink** (persistence) **+ broadcast sink** → `LogBroadcaster` → SSE endpoint → React `/logs` page.

## Why before caching?
Caching changes runtime behavior (hits, misses, invalidation). Having live log streaming in place first makes the caching phase observable — you can watch cache hits and invalidations stream by while testing.

## Architecture

- **Serilog** is the logging backend. It plugs into `Microsoft.Extensions.Logging`, so `ILogger<T>` injection keeps working everywhere unchanged — **no call site changes, DI is the standard ambient `ILogger<T>`**.
- Two sinks: a **rolling File sink** (persistence — satisfies "store to log files") and a custom **BroadcastSink** (live fan-out for streaming).
- `LogBroadcaster` — a DI **singleton**: a capped ring buffer of recent entries + pub/sub to live subscribers.
- API exposes **`GET /logs/stream`** (SSE, primary — consistent with the chat SSE) and **`GET /logs?since=`** (polling, the 3-second-timer alternative).
- Frontend: a `logService`, a `/logs` route + page, and a nav-menu entry in the header.

```
ILogger<T> (injected everywhere)
  │
Serilog  ──► File sink   → logs/document-rag-YYYYMMDD.log   (persistence)
  │      └─► BroadcastSink → LogBroadcaster (ring buffer + subscribers)
  │                              │
GET /logs/stream (SSE) ──────────┘  data: {json log entry}\n\n
  │
React /logs page (EventSource) — color-coded, auto-scroll, level filter
```

---

## NuGet packages (API project)

| Package | Purpose |
|---|---|
| `Serilog.AspNetCore` | Serilog + host integration + request logging (`Console` sink included) |
| `Serilog.Sinks.File` | rolling file sink |

---

## Sub-phases

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **6.1 Logging infrastructure (Serilog)** | host wiring, file sink, `ILogger<T>` via DI | Phase 1 |
| **6.2 Log broadcaster & custom sink** | `LogBroadcaster` + Serilog `BroadcastSink` | 6.1 |
| **6.3 Log endpoints** | SSE `/logs/stream` + polling `/logs` | 6.2 |
| **6.4 Instrument the application** | `ILogger<T>` logging across services & endpoints | 6.1; Phases 2–4 code |
| **6.5 Frontend /logs page & nav** | `logService`, `LogsPage`, route, nav menu | Phase 5, 6.3 |

---

## Sub-phase 6.1 — Logging infrastructure (Serilog)

> **Delivers:** Serilog wired into the host with console + rolling file sinks; `ILogger<T>` resolves via DI. · **Depends on:** Phase 1. · **Checkpoint:** app logs to the console and to `logs/document-rag-YYYYMMDD.log`; an injected `ILogger<T>` writes entries.

### 6.1.1 — Log entry model (in Services project)

Create `src/Backend/Document-Rag.Services/Logging/LogEntry.cs`:

```csharp
namespace Document_Rag.Services.Logging;

public record LogEntry(
    long Sequence,             // monotonically increasing — used as the polling cursor
    DateTimeOffset Timestamp,
    string Level,              // "Information", "Warning", "Error", ...
    string Category,           // SourceContext (the ILogger<T> category)
    string Message,
    string? Exception);
```

### 6.1.2 — Configure Serilog (in API project)

`Serilog` is configured on the host. The `UseSerilog((context, services, config) => …)` overload runs after the DI container is built, so it can resolve the `LogBroadcaster` (built in 6.2) for the broadcast sink.

In `Program.cs`, before `builder.Build()`:

```csharp
using Serilog;
using Document_Rag.Services.Logging;

builder.Services.AddSingleton<LogBroadcaster>();   // see 6.2

builder.Host.UseSerilog((context, services, config) => config
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        path: "logs/document-rag-.log",
        rollingInterval: RollingInterval.Day,
        shared: true,           // safe concurrent write + periodic flush
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
    .WriteTo.Sink(new BroadcastSink(services.GetRequiredService<LogBroadcaster>())));   // see 6.2
```

After `var app = builder.Build();`, add request logging early in the pipeline:
```csharp
app.UseSerilogRequestLogging();   // one tidy log line per HTTP request
```

`appsettings.json` — add a `Serilog` section to tune levels:
```json
"Serilog": {
  "MinimumLevel": {
    "Default": "Information",
    "Override": {
      "Microsoft.AspNetCore": "Warning",
      "Microsoft.EntityFrameworkCore.Database.Command": "Information"
    }
  }
}
```

**DI for logging:** nothing extra is needed for `ILogger<T>` — the host registers it and Serilog routes it. Inject `ILogger<MyService>` into any service/endpoint as usual (sub-phase 6.4). Only the `LogBroadcaster` needs explicit registration (above).

**Docker:** logs are written to `logs/` inside the API container. To persist them across restarts, mount a volume for the API service in `docker-compose.yml` (e.g. `./logs:/app/logs`). Optional for the MVP.

---

## Sub-phase 6.2 — Log broadcaster & custom sink

> **Delivers:** the in-memory fan-out (ring buffer + subscribers) and the Serilog sink that feeds it. · **Depends on:** 6.1. · **Checkpoint:** every log event lands in the broadcaster's recent buffer and reaches live subscribers.

### 6.2.1 — LogBroadcaster (in Services project)

Create `src/Backend/Document-Rag.Services/Logging/LogBroadcaster.cs`:

```csharp
namespace Document_Rag.Services.Logging;

using System.Collections.Concurrent;
using System.Threading.Channels;

public class LogBroadcaster
{
    private const int Capacity = 1000;                       // ring buffer size
    private readonly ConcurrentQueue<LogEntry> _recent = new();
    private readonly ConcurrentDictionary<Guid, Channel<LogEntry>> _subscribers = new();
    private long _sequence;

    public LogEntry Publish(DateTimeOffset ts, string level, string category, string message, string? exception)
    {
        var entry = new LogEntry(Interlocked.Increment(ref _sequence), ts, level, category, message, exception);

        _recent.Enqueue(entry);
        while (_recent.Count > Capacity && _recent.TryDequeue(out _)) { }

        foreach (var ch in _subscribers.Values) ch.Writer.TryWrite(entry);   // non-blocking fan-out
        return entry;
    }

    public IReadOnlyList<LogEntry> Recent() => _recent.ToArray();

    // Polling: entries newer than `since`, plus the current cursor.
    public (IReadOnlyList<LogEntry> Entries, long Cursor) Since(long since) =>
        (_recent.Where(e => e.Sequence > since).ToArray(), _sequence);

    // SSE: a bounded per-subscriber channel that drops oldest under back-pressure.
    public (ChannelReader<LogEntry> Reader, IDisposable Subscription) Subscribe()
    {
        var ch = Channel.CreateBounded<LogEntry>(
            new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
        var id = Guid.NewGuid();
        _subscribers[id] = ch;
        return (ch.Reader, new Subscription(() =>
        {
            _subscribers.TryRemove(id, out _);
            ch.Writer.TryComplete();
        }));
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
```

### 6.2.2 — BroadcastSink (in Services project)

Create `src/Backend/Document-Rag.Services/Logging/BroadcastSink.cs`. This is a Serilog `ILogEventSink` that maps each event onto the broadcaster:

```csharp
namespace Document_Rag.Services.Logging;

using Serilog.Core;
using Serilog.Events;

public class BroadcastSink(LogBroadcaster broadcaster, IFormatProvider? formatProvider = null) : ILogEventSink
{
    public void Emit(LogEvent e)
    {
        var category = e.Properties.TryGetValue("SourceContext", out var sc)
            ? sc.ToString().Trim('"')
            : string.Empty;

        broadcaster.Publish(
            e.Timestamp,
            e.Level.ToString(),
            category,
            e.RenderMessage(formatProvider),
            e.Exception?.ToString());
    }
}
```

The sink is instantiated in the Serilog config (6.1.2) with the DI-resolved `LogBroadcaster` — it is not itself a DI service.

---

## Sub-phase 6.3 — Log endpoints

> **Delivers:** the SSE stream and the polling endpoint. · **Depends on:** 6.2. · **Checkpoint:** `curl --no-buffer /logs/stream` shows live entries; `GET /logs?since=0` returns recent entries + a cursor.

### 6.3.1 — Log endpoints (in API project)

Create `src/Backend/Document-Rag.Api/Endpoints/LogEndpoints.cs`:

```csharp
using System.Text.Json;
using Document_Rag.Services.Logging;

namespace Document_Rag.Api.Endpoints;

public static class LogEndpoints
{
    public static void MapLogEndpoints(this WebApplication app)
    {
        // Live stream (SSE). GET with no body/custom headers → the frontend can use EventSource.
        app.MapGet("/logs/stream", async (LogBroadcaster broadcaster, HttpResponse response, HttpContext ctx) =>
        {
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers.Connection = "keep-alive";

            // Backfill the recent buffer so the page isn't empty on connect
            foreach (var entry in broadcaster.Recent())
                await WriteEvent(response, entry);
            await response.Body.FlushAsync();

            var (reader, subscription) = broadcaster.Subscribe();
            using (subscription)
            {
                try
                {
                    await foreach (var entry in reader.ReadAllAsync(ctx.RequestAborted))
                    {
                        await WriteEvent(response, entry);
                        await response.Body.FlushAsync();
                    }
                }
                catch (OperationCanceledException) { /* client disconnected — normal */ }
            }
            return Results.Empty;
        });

        // Polling fallback — GET /logs?since=<cursor>; the frontend calls this on a 3s timer.
        app.MapGet("/logs", (LogBroadcaster broadcaster, long since = 0) =>
        {
            var (entries, cursor) = broadcaster.Since(since);
            return Results.Ok(new { cursor, entries });
        });
    }

    private static Task WriteEvent(HttpResponse response, LogEntry entry) =>
        response.WriteAsync($"data: {JsonSerializer.Serialize(entry)}\n\n");
}
```

Map it in `Program.cs`: `app.MapLogEndpoints();`

---

## Sub-phase 6.4 — Instrument the application

> **Delivers:** meaningful logs across the whole system via injected `ILogger<T>`. · **Depends on:** 6.1; touches services/endpoints from Phases 2–4. · **Checkpoint:** uploading a document and asking a question produces an informative trail across ingestion → search → chat.

Inject `ILogger<T>` (constructor injection — DI) into every service and add structured log statements. Log *whenever it helps an operator understand what happened*:

| Where | Level | What to log |
|---|---|---|
| `DocumentIngestionService` | Information | ingest start (`{FileName}`, `{Bytes}`), dedup hit (409), auto-replace, chunk count, embedding batches, tags written, done |
| `VectorSearchService` | Information / Debug | tag-matched doc count; chunk count returned; per-chunk distances at Debug |
| `PromptBuilder` | Information | no-context short-circuit (question had no chunks over threshold) |
| Chat endpoint | Information | message received, stream start/end, assistant length, title generated |
| `TagGenerationService` | **Warning** | tag JSON parse failure (replaces the empty `catch`) |
| Auto-title helper | **Warning** | title generation failure (replaces the empty `catch`) |
| Converters | Warning / Error | parse fallback or failure per file type |
| `FileStorageService` | Information | file saved / deleted |
| Session & document endpoints | Information | create / rename / delete |

Use structured templates (not string interpolation) so properties are captured:
```csharp
public class DocumentIngestionService(
    AppDbContext db,
    /* … existing deps … */
    ILogger<DocumentIngestionService> logger)
{
    public async Task<Document> IngestAsync(IFormFile file)
    {
        logger.LogInformation("Ingesting {FileName} ({Bytes} bytes)", file.FileName, file.Length);
        // …
        logger.LogInformation("Indexed {FileName}: {ChunkCount} chunks", file.FileName, allChunks.Count);
        // …
    }
}
```

Replace the **empty `catch {}`** blocks introduced earlier (tag generation 2.4, auto-title 3.4) with logged catches:
```csharp
catch (Exception ex)
{
    logger.LogWarning(ex, "Tag generation failed for document — continuing without tags.");
    return ([], null);
}
```

`app.UseSerilogRequestLogging()` (from 6.1) already emits one summary line per HTTP request, so endpoints don't each need to log "request received".

> These edits add an `ILogger<T>` constructor parameter to services defined in earlier phases — additive only; DI supplies the logger automatically.

---

## Sub-phase 6.5 — Frontend /logs page & nav

> **Delivers:** a `logService`, the `/logs` route + page, and a header nav menu. · **Depends on:** Phase 5 (shell, routing, services), 6.3. · **Checkpoint:** `/logs` is reachable from the nav, streams entries live, color-codes by level, auto-scrolls, and filters by level.

### 6.5.1 — Log service (in `src/services/`)

Create `src/services/logService.ts`:

```typescript
import { http } from "./http";

export interface LogEntry {
  sequence: number;
  timestamp: string;
  level: string;       // "Information" | "Warning" | "Error" | "Debug" | "Verbose"
  category: string;
  message: string;
  exception?: string | null;
}

export const logService = {
  // Live SSE via EventSource — GET endpoint, auto-reconnects. Returns an unsubscribe fn.
  stream(onLog: (entry: LogEntry) => void): () => void {
    const es = new EventSource("/api/logs/stream");
    es.onmessage = (e) => onLog(JSON.parse(e.data) as LogEntry);
    return () => es.close();
  },

  // Polling fallback — call every 3s with the last cursor.
  since: (cursor: number): Promise<{ cursor: number; entries: LogEntry[] }> =>
    http(`/logs?since=${cursor}`),
};
```

EventSource is fine here (unlike the chat stream) because `/logs/stream` is a plain `GET` with no body or custom headers — and it auto-reconnects, which is exactly what a log tail wants.

### 6.5.2 — Route + nav menu (touches Phase 5 shell)

Add the route under `RootLayout` in `routes.tsx`:
```tsx
{ path: "logs", element: <LogsPage /> },
```

Add a nav menu to the header in `RootLayout` (shadcn `Button` + React Router `NavLink`, active state via token classes — no hard-coded colors):
```tsx
import { NavLink } from "react-router";
import { Button } from "@/components/ui/button";

const linkClass = ({ isActive }: { isActive: boolean }) =>
  isActive ? "text-foreground" : "text-muted-foreground";

<nav className="flex items-center gap-1">
  <Button variant="ghost" asChild><NavLink to="/" className={linkClass}>Chat</NavLink></Button>
  <Button variant="ghost" asChild><NavLink to="/logs" className={linkClass}>Logs</NavLink></Button>
</nav>
```

### 6.5.3 — LogsPage (in `src/pages/`)

Create `src/pages/LogsPage.tsx`. Subscribe on mount, accumulate (cap last 1000), render in a shadcn `ScrollArea`:

```tsx
import { useEffect, useRef, useState } from "react";
import { logService, type LogEntry } from "@/services/logService";
import { ScrollArea } from "@/components/ui/scroll-area";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";

// Semantic level coloring (data, not theming) — Tailwind utilities, no manual CSS.
const levelColor: Record<string, string> = {
  Error: "text-red-500",
  Warning: "text-amber-500",
  Information: "text-foreground",
  Debug: "text-muted-foreground",
  Verbose: "text-muted-foreground",
};

export function LogsPage() {
  const [logs, setLogs] = useState<LogEntry[]>([]);
  const [filter, setFilter] = useState<string | null>(null);   // null = all levels
  const bottomRef = useRef<HTMLDivElement>(null);

  useEffect(() => logService.stream((entry) =>
    setLogs((prev) => [...prev.slice(-999), entry])), []);      // cap last 1000

  const shown = filter ? logs.filter((l) => l.level === filter) : logs;

  useEffect(() => { bottomRef.current?.scrollIntoView({ behavior: "smooth" }); }, [shown.length]);

  return (
    <div className="flex h-full flex-col gap-2 p-4">
      <div className="flex items-center gap-2">
        {["Error", "Warning", "Information", "Debug"].map((lvl) => (
          <Button key={lvl} size="sm"
            variant={filter === lvl ? "default" : "outline"}
            onClick={() => setFilter(filter === lvl ? null : lvl)}>
            {lvl}
          </Button>
        ))}
        <Button size="sm" variant="ghost" onClick={() => setLogs([])}>Clear</Button>
      </div>

      <ScrollArea className="flex-1 rounded-md border font-mono text-xs">
        <div className="p-3">
          {shown.map((l) => (
            <div key={l.sequence} className="flex gap-2 py-0.5">
              <span className="text-muted-foreground">{new Date(l.timestamp).toLocaleTimeString()}</span>
              <Badge variant="outline" className={levelColor[l.level]}>{l.level}</Badge>
              <span className="text-muted-foreground">{l.category}</span>
              <span className={levelColor[l.level]}>{l.message}</span>
            </div>
          ))}
          <div ref={bottomRef} />
        </div>
      </ScrollArea>
    </div>
  );
}
```

**Beautiful + responsive:** monospace rows, per-level color, timestamp + category, level-filter buttons, clear, auto-scroll to newest. Lives inside the responsive shell — full-width on mobile, beside the (collapsed) sidebar on desktop. Level colors use Tailwind utilities for *data* coloring (errors red, warnings amber); theming still flows through tokens, and there is no manual CSS.

> Auto-scroll refinement (optional): pause auto-scroll when the user scrolls up, resume when they return to the bottom.

---

## Verify Phase 6 Complete

- [ ] **(6.1)** `ILogger<T>` resolves via DI in services/endpoints; entries appear in the console
- [ ] **(6.1)** Rolling log files are written under `logs/` (e.g. `logs/document-rag-YYYYMMDD.log`)
- [ ] **(6.3)** `curl --no-buffer http://localhost:5000/logs/stream` streams new entries live as they happen
- [ ] **(6.3)** `GET /logs?since=0` returns recent entries plus a numeric `cursor`
- [ ] **(6.4)** Uploading a document and asking a question produce informative logs across ingestion → search → chat
- [ ] **(6.4)** Tag/title generation failures log a `Warning` (the empty `catch` blocks are gone)
- [ ] **(6.5)** `/logs` is reachable from the header nav menu; active route highlighted; responsive
- [ ] **(6.5)** Logs stream live into the page, color-coded by level, auto-scrolling; the level filter and clear work
