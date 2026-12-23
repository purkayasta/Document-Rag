using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Document_Rag.Api.Logging;
using Document_Rag.Services.Logging;
using Document_Rag.Services.Models.Logging;

namespace Document_Rag.Api.Endpoints;

public static class LogEndpoints
{
    /// <summary>How often an open stream checks the buffer for new entries.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Longest an open stream stays silent before it sends a heartbeat event.</summary>
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    /// <summary>Sent once when the stream opens, so the response headers go out before any entry is logged.</summary>
    private const string ReadyEventType = "ready";

    /// <summary>Sent after <see cref="HeartbeatInterval"/> without entries, so proxies don't drop an idle connection.</summary>
    private const string HeartbeatEventType = "heartbeat";

    public static void MapLogEndpoints(this WebApplication app)
    {
        // SSE of the log: a new connection first replays every entry still in the buffer (the newest
        // 1000), oldest first, then streams new ones as they are logged. Each entry event's id is the entry's
        // Sequence: a reconnecting EventSource sends Last-Event-ID and resumes where it left off; a client
        // opening a fresh connection itself can pass ?since= for the same effect. The named "ready" and
        // "heartbeat" events carry no id and no entry (data: null), so they don't move the resume point and
        // EventSource's onmessage, which only sees unnamed events, ignores them.
        app.MapGet("/logs/stream", (LogBuffer buffer, HttpRequest request, long? since, CancellationToken cancellationToken) =>
        {
            var after = long.TryParse(request.Headers["Last-Event-ID"], out var lastEventId)
                ? lastEventId
                : since ?? 0;
            return TypedResults.ServerSentEvents(StreamLogsAsync(buffer, after, cancellationToken));
        }).AsSystemEndpoint();
    }

    private static async IAsyncEnumerable<SseItem<LogEntry?>> StreamLogsAsync(
        LogBuffer buffer, long after, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // ServerSentEvents only sends the response headers with the first event; without this the client
        // would sit in "connecting" until something is logged.
        yield return new SseItem<LogEntry?>(null, ReadyEventType);
        var lastSentAt = Stopwatch.GetTimestamp();

        while (true)
        {
            // A client disconnect cancels the wait for the buffer or the delay; either way the stream just ends.
            IReadOnlyList<LogEntry> entries;
            try
            {
                entries = await buffer.GetEntriesAfterAsync(after, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }

            foreach (var entry in entries)
            {
                after = entry.Sequence;
                yield return new SseItem<LogEntry?>(entry) { EventId = entry.Sequence.ToString() };
            }

            if (entries.Count > 0)
            {
                lastSentAt = Stopwatch.GetTimestamp();
            }
            else if (Stopwatch.GetElapsedTime(lastSentAt) >= HeartbeatInterval)
            {
                yield return new SseItem<LogEntry?>(null, HeartbeatEventType);
                lastSentAt = Stopwatch.GetTimestamp();
            }

            try
            {
                await Task.Delay(PollInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }
}
