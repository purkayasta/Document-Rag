using System.Text.Json;
using Document_Rag.Services.Logging;

namespace Document_Rag.Api.Endpoints;

public static class LogEndpoints
{
    public static void MapLogEndpoints(this WebApplication app)
    {
        // Live stream (SSE). Plain GET → the frontend can use EventSource.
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

        // Polling fallback — GET /logs?since=<cursor>; the frontend calls this on a timer.
        app.MapGet("/logs", (LogBroadcaster broadcaster, long since = 0) =>
        {
            var (entries, cursor) = broadcaster.Since(since);
            return Results.Ok(new { cursor, entries });
        });
    }

    private static Task WriteEvent(HttpResponse response, LogEntry entry) =>
        response.WriteAsync($"data: {JsonSerializer.Serialize(entry)}\n\n");
}
