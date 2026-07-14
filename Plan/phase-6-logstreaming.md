# Phase 6 — LogStreaming

## Goal
Structured application logging across the whole backend, shipped over **OpenTelemetry (OTLP)** to Grafana Loki for durable storage and dashboards, and **streamed live** to a dedicated `/logs` page in the frontend.

Flow: `ILogger<T>` (DI) → OpenTelemetry Logging → **OTLP exporter** (→ Grafana Alloy → Loki, for persistence + dashboards) **+ in-process log processor** → `LogBroadcaster` → SSE endpoint → React `/logs` page.

## Why before caching?
Caching changes runtime behavior (hits, misses, invalidation). Having live log streaming in place first makes the caching phase observable — you can watch cache hits and invalidations stream by while testing.

## Why OpenTelemetry over Serilog?
- **Vendor-neutral wire format (OTLP)** — the same protocol Loki, Grafana Cloud, Tempo, and virtually every modern backend speaks. Serilog's sink model is proprietary per-destination (`Serilog.Sinks.File`, `Serilog.Sinks.Grafana.Loki`, …); OTLP is one exporter that works with anything downstream.
- **One instrumentation surface for logs, traces, and metrics.** This phase only wires up logs, but the same `OpenTelemetry.Extensions.Hosting` setup is what traces/metrics would plug into later — no new library, just more exporters, if that's ever needed.
- **Plugs into the same `ILogger<T>`** applications already use — no call-site changes versus the Serilog approach; only the host wiring in `Program.cs` differs.
- **Grafana-native path** — Loki ingests OTLP logs directly, and Grafana queries Loki natively. This is the path the user asked for explicitly (Loki + Grafana dashboards), rather than routing through a Serilog-specific sink first.

## Architecture

- **Services project**: `LogBroadcaster` (unchanged in shape from the original design) + a new OpenTelemetry `BroadcastLogProcessor` that feeds it.
- **API project**: OpenTelemetry logging configured on the host in `Program.cs`; `LogEndpoints` (SSE + polling) unchanged.
- **Infra**: `docker-compose.yml` gains `alloy` (OTLP receiver → Loki), `loki` (log storage), and `grafana` (dashboards over Loki) — see Phase 1's compose file, extended here.

```
ILogger<T> (injected everywhere)
  │
OpenTelemetry Logging  ──► OTLP exporter → Grafana Alloy (4318) → Loki   (persistence + Grafana dashboards)
  │                    └─► BroadcastLogProcessor → LogBroadcaster (ring buffer + subscribers)
  │                                                     │
GET /logs/stream (SSE) ──────────────────────────────────┘  data: {json log entry}\n\n
  │
React /logs page (EventSource) — color-coded, auto-scroll, level filter
```

The in-app `/logs` page and the Grafana dashboards are **two consumers of the same log stream**, not two separate logging systems — the app's own SSE page is for a quick live tail while developing/demoing; Grafana is for querying history and building dashboards once Loki has retained it.

---

## NuGet packages (API project)

| Package | Purpose |
|---|---|
| `OpenTelemetry.Extensions.Hosting` | `AddOpenTelemetry()` host integration |
| `OpenTelemetry.Exporter.OpenTelemetryProtocol` | OTLP exporter (logs → Alloy) |
| `OpenTelemetry.Exporter.Console` | Console exporter — dev-time visibility, mirrors what the Serilog console sink gave before |

No Serilog packages (`Serilog.AspNetCore`, `Serilog.Sinks.File`) are referenced.

---

## Sub-phases

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **6.1 Logging infrastructure (OpenTelemetry)** | host wiring, OTLP + console exporters, `ILogger<T>` via DI | Phase 1 |
| **6.2 Log broadcaster & custom processor** | `LogBroadcaster` + `BroadcastLogProcessor` | 6.1 |
| **6.3 Log endpoints** | SSE `/logs/stream` + polling `/logs` | 6.2 |
| **6.4 Instrument the application** | `ILogger<T>` logging across services & endpoints | 6.1; Phases 2–4 code |
| **6.5 Loki + Grafana infra** | `alloy`/`loki`/`grafana` services in `docker-compose.yml`, a starter dashboard | 6.1 |
| **6.6 Frontend /logs page & nav** | `logService`, `LogsPage`, route, nav menu | Phase 5, 6.3 |

---

## Sub-phase 6.1 — Logging infrastructure (OpenTelemetry)

> **Delivers:** OpenTelemetry wired into the host with console + OTLP exporters; `ILogger<T>` resolves via DI unchanged. · **Depends on:** Phase 1. · **Checkpoint:** app logs to the console and successfully exports to the OTLP endpoint (confirmed once Alloy is up in 6.5); an injected `ILogger<T>` writes entries.

### 6.1.1 — Log entry model (in Services project)

Create `src/Backend/Document-Rag.Services/Logging/LogEntry.cs` — this is the shape the app's own `/logs` page consumes; it's independent of what gets shipped to Loki, which uses OTLP's own `LogRecord` shape:

```csharp
namespace Document_Rag.Services.Logging;

public record LogEntry(
    long Sequence,             // monotonically increasing — used as the polling cursor
    DateTimeOffset Timestamp,
    string Level,              // "Information", "Warning", "Error", ...
    string Category,           // the ILogger<T> category
    string Message,
    string? Exception);
```

### 6.1.2 — Configure OpenTelemetry logging (in API project)

In `Program.cs`, before `builder.Build()`:

```csharp
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using Document_Rag.Services.Logging;

builder.Services.AddSingleton<LogBroadcaster>();   // see 6.2

builder.Logging.ClearProviders();
builder.Logging.AddOpenTelemetry(otel =>
{
    otel.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("document-rag-api"));
    otel.IncludeFormattedMessage = true;
    otel.IncludeScopes = true;

    otel.AddConsoleExporter();   // dev-time visibility

    otel.AddOtlpExporter(o =>
    {
        o.Endpoint = new Uri(builder.Configuration["Otel:OtlpEndpoint"] ?? "http://localhost:4318");
        o.Protocol = OpenTelemetry.Exporter.OtlpExportProtocol.HttpProtobuf;
    });

    // Feeds the in-app SSE log page — see 6.2
    otel.AddProcessor(sp => new BroadcastLogProcessor(
        sp.GetRequiredService<LogBroadcaster>()));
});
```

> `AddProcessor` on `OpenTelemetryLoggerOptions` takes a factory that can resolve from the app's DI container — confirm this against the installed `OpenTelemetry.Extensions.Hosting` version; some releases require resolving the processor's dependency (`LogBroadcaster`) via `builder.Services.AddSingleton<BroadcastLogProcessor>()` and referencing that registration instead of `new`-ing it inline.

`appsettings.json` — add the OTLP endpoint (defaults to Alloy's HTTP receiver port, 4318):
```json
"Otel": {
  "OtlpEndpoint": "http://localhost:4318"
}
```

In `docker-compose.yml` (6.5), the API container's `Otel__OtlpEndpoint` points at `http://alloy:4318` instead.

**DI for logging:** nothing extra is needed for `ILogger<T>` — the host registers it and OpenTelemetry routes it, exactly like Serilog did. Inject `ILogger<MyService>` into any service/endpoint as usual (sub-phase 6.4). Only `LogBroadcaster` (and, depending on the DI note above, `BroadcastLogProcessor`) need explicit registration.

**Request logging:** OpenTelemetry's logging provider has no built-in one-line request-logging helper the way `UseSerilogRequestLogging()` did. A short custom middleware covers the same need:

```csharp
app.Use(async (ctx, next) =>
{
    var logger = ctx.RequestServices.GetRequiredService<ILogger<Program>>();
    await next();
    logger.LogInformation("{Method} {Path} -> {StatusCode}", ctx.Request.Method, ctx.Request.Path, ctx.Response.StatusCode);
});
```

> Optional bonus, not required for this phase: MAF (Phase 3) and `OpenTelemetry.Instrumentation.AspNetCore` both emit OTel **traces** for free once the tracing provider is added alongside the logging one — worth revisiting later if request/agent tracing becomes useful, but out of scope here since the ask was specifically about logs.

---

## Sub-phase 6.2 — Log broadcaster & custom processor

> **Delivers:** the in-memory fan-out (ring buffer + subscribers) and the OpenTelemetry processor that feeds it. · **Depends on:** 6.1. · **Checkpoint:** every log record lands in the broadcaster's recent buffer and reaches live subscribers, in addition to being exported via OTLP.

### 6.2.1 — LogBroadcaster (in Services project)

Create `src/Backend/Document-Rag.Services/Logging/LogBroadcaster.cs` — unchanged from a Serilog-based design; it doesn't know or care what upstream logging framework feeds it:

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

### 6.2.2 — BroadcastLogProcessor (in Services project)

Create `src/Backend/Document-Rag.Services/Logging/BroadcastLogProcessor.cs`. This is an OpenTelemetry `BaseProcessor<LogRecord>` — the OTel equivalent of Serilog's `ILogEventSink` — that maps each emitted log record onto the broadcaster, in parallel with (not instead of) the OTLP export:

```csharp
namespace Document_Rag.Services.Logging;

using OpenTelemetry;
using OpenTelemetry.Logs;

public class BroadcastLogProcessor(LogBroadcaster broadcaster) : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord record)
    {
        broadcaster.Publish(
            record.Timestamp,
            record.LogLevel.ToString(),
            record.CategoryName ?? string.Empty,
            record.FormattedMessage ?? record.Body ?? string.Empty,
            record.Exception?.ToString());
    }
}
```

> Confirm `LogRecord`'s exact property names (`FormattedMessage` vs `Body`, `CategoryName`) against the installed `OpenTelemetry.Api`/`OpenTelemetry` package version — these have shifted slightly across releases.

Processors run for every log record regardless of exporter — adding `BroadcastLogProcessor` alongside the OTLP exporter (6.1.2) does not affect what gets shipped to Loki; it's a second, independent consumer of the same pipeline.

---

## Sub-phase 6.3 — Log endpoints

> **Delivers:** the SSE stream and the polling endpoint. · **Depends on:** 6.2. · **Checkpoint:** `curl --no-buffer /logs/stream` shows live entries; `GET /logs?since=0` returns recent entries + a cursor.

### 6.3.1 — Log endpoints (in API project)

Create `src/Backend/Document-Rag.Api/Endpoints/LogEndpoints.cs` — unchanged from a Serilog-based design, since it only ever talked to `LogBroadcaster`:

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

> **Delivers:** meaningful logs across the whole system via injected `ILogger<T>`. · **Depends on:** 6.1; touches services/endpoints from Phases 2–4. · **Checkpoint:** uploading a document and asking a question produces an informative trail across ingestion → search → chat, visible both in the app's `/logs` page and in Grafana/Loki.

Inject `ILogger<T>` (constructor injection — DI) into every service and add structured log statements — this part is identical to the Serilog-based plan; only the host wiring underneath changed. Log *whenever it helps an operator understand what happened*:

| Where | Level | What to log |
|---|---|---|
| `DocumentIngestionService` | Information | ingest start (`{FileName}`, `{Bytes}`), dedup hit (409), auto-replace, semantic chunk count + boundary count, embedding batches, tags written, done |
| `ChunkingService` | Debug | sentence count per section, computed breakpoint threshold, resulting chunk count |
| `VectorSearchService` | Information / Debug | tag-matched doc count; chunk count returned; per-chunk distances at Debug |
| `PromptBuilder` | Information | no-context short-circuit (question had no chunks over threshold) |
| Chat endpoint | Information | message received, stream start/end, assistant length, title generated |
| `TagGenerationService` | **Warning** | tag JSON parse failure (replaces the empty `catch`) |
| Auto-title helper | **Warning** | title generation failure (replaces the empty `catch`) |
| Converters | Warning / Error | parse fallback or failure per file type |
| `FileStorageService` | Information | file saved / deleted |
| Session & document endpoints | Information | create / rename / delete |

Use structured templates (not string interpolation) so properties are captured — OpenTelemetry preserves these as structured attributes on the exported `LogRecord`, the same way Serilog preserved them as event properties:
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

The request-logging middleware (6.1.2) already emits one summary line per HTTP request, so endpoints don't each need to log "request received".

> These edits add an `ILogger<T>` constructor parameter to services defined in earlier phases — additive only; DI supplies the logger automatically.

---

## Sub-phase 6.5 — Loki + Grafana infra

> **Delivers:** the `alloy`/`loki`/`grafana` services added to `docker-compose.yml`, wired so the API's OTLP export lands in Loki and is queryable in Grafana. · **Depends on:** 6.1 (OTLP exporter configured). · **Checkpoint:** `docker-compose up` brings up the whole log pipeline; a log line emitted by the API is visible in Grafana's Explore view within a few seconds.

### 6.5.1 — Alloy config

Create `src/Backend/otel/alloy-config.alloy` (Grafana Alloy's config format) — receives OTLP over HTTP and forwards logs to Loki:

```
otelcol.receiver.otlp "default" {
  http {}
  output {
    logs = [otelcol.exporter.loki.default.input]
  }
}

otelcol.exporter.loki "default" {
  forward_to = [loki.write.default.receiver]
}

loki.write "default" {
  endpoint {
    url = "http://loki:3100/loki/api/v1/push"
  }
}
```

### 6.5.2 — docker-compose.yml additions

Extend the `docker-compose.yml` from Phase 1 with:

```yaml
  alloy:
    image: grafana/alloy:latest
    command: ["run", "--server.http.listen-addr=0.0.0.0:12345", "/etc/alloy/config.alloy"]
    volumes:
      - ./src/Backend/otel/alloy-config.alloy:/etc/alloy/config.alloy:ro
    ports:
      - "4318:4318"    # OTLP HTTP receiver — the API's Otel__OtlpEndpoint target
    depends_on:
      - loki

  loki:
    image: grafana/loki:latest
    ports:
      - "3100:3100"
    volumes:
      - loki_data:/loki

  grafana:
    image: grafana/grafana:latest
    ports:
      - "3000:3000"
    environment:
      GF_AUTH_ANONYMOUS_ENABLED: "true"    # MVP/local-only convenience — no auth needed for a single local user
      GF_AUTH_ANONYMOUS_ORG_ROLE: "Admin"
    volumes:
      - grafana_data:/var/lib/grafana
    depends_on:
      - loki
```

Add `loki_data` and `grafana_data` to the top-level `volumes:` block. Set the API's `Otel__OtlpEndpoint` to `http://alloy:4318` in its `environment:` block.

Grafana needs Loki added as a data source once (Explore → add data source → Loki → URL `http://loki:3100`) — this is a one-time manual step for the MVP; automating it via Grafana's provisioning config is a reasonable follow-up but not required to see logs.

---

## Sub-phase 6.6 — Frontend /logs page & nav

> **Delivers:** a `logService`, the `/logs` route + page, and a header nav menu. · **Depends on:** Phase 5 (shell, routing, services), 6.3. · **Checkpoint:** `/logs` is reachable from the nav, streams entries live, color-codes by level, auto-scrolls, and filters by level.

### 6.6.1 — Log service (in `src/services/`)

Create `src/services/logService.ts`:

```typescript
import { http } from "./http";

export interface LogEntry {
  sequence: number;
  timestamp: string;
  level: string;       // "Information" | "Warning" | "Error" | "Debug" | "Trace"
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

### 6.6.2 — Route + nav menu (touches Phase 5 shell)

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

### 6.6.3 — LogsPage (in `src/pages/`)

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
  Trace: "text-muted-foreground",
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

**Beautiful + responsive:** monospace rows, per-level color, timestamp + category, level-filter buttons, clear, auto-scroll to newest. Lives inside the responsive shell — full-width on mobile, beside the (collapsed) sidebar on desktop. Level colors use Tailwind utilities for *data* coloring (errors red, warnings amber); theming still flows through tokens, and there is no manual CSS. The 1000-entry cap here is just the in-app quick-tail buffer — full history lives in Loki, queryable from Grafana without a cap.

> Auto-scroll refinement (optional): pause auto-scroll when the user scrolls up, resume when they return to the bottom.
