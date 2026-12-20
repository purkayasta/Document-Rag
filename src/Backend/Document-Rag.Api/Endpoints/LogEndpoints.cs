using System.Text.Json;
using Document_Rag.Services.Logging;
using Document_Rag.Services.Models.Logging;

namespace Document_Rag.Api.Endpoints;

public static class LogEndpoints
{
    public static void MapLogEndpoints(this WebApplication app)
    {
        app.MapGet("/logs/stream", async (LogBroadcaster broadcaster, HttpResponse response, HttpContext ctx) =>
        {
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers.Connection = "keep-alive";

            var cancellationToken = ctx.RequestAborted;
            try
            {
                foreach (var entry in broadcaster.Recent())
                    await WriteEvent(response, entry, cancellationToken);
                await response.Body.FlushAsync(cancellationToken);

                var (reader, subscription) = broadcaster.Subscribe();
                using (subscription)
                {
                    await foreach (var entry in reader.ReadAllAsync(cancellationToken))
                    {
                        await WriteEvent(response, entry, cancellationToken);
                        await response.Body.FlushAsync(cancellationToken);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            return Results.Empty;
        });

        app.MapGet("/logs", (LogBroadcaster broadcaster, long since = 0) =>
        {
            var (entries, cursor) = broadcaster.Since(since);
            return Results.Ok(new { cursor, entries });
        });
    }

    private static Task WriteEvent(HttpResponse response, LogEntry entry, CancellationToken cancellationToken) =>
        response.WriteAsync($"data: {JsonSerializer.Serialize(entry, JsonSerializerOptions.Web)}\n\n", cancellationToken);
}
