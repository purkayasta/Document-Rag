using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Document_Rag.Services.Logging;
using Document_Rag.Services.Models.Logging;

namespace Document_Rag.Api.Endpoints;

public static class LogEndpoints
{
    /// <summary>How often an open stream checks the buffer for new entries.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    public static void MapLogEndpoints(this WebApplication app)
    {
        // SSE of entries logged from the moment the client connects. Each event's id is the entry's
        // Sequence: a reconnecting EventSource sends Last-Event-ID and resumes where it left off; a client
        // opening a fresh connection itself can pass ?since= for the same effect.
        app.MapGet("/logs/stream", (LogBuffer buffer, HttpRequest request, long? since, CancellationToken cancellationToken) =>
        {
            var after = long.TryParse(request.Headers["Last-Event-ID"], out var lastEventId)
                ? lastEventId
                : since ?? buffer.LatestSequence;
            return TypedResults.ServerSentEvents(StreamLogsAsync(buffer, after, cancellationToken));
        });
    }

    private static async IAsyncEnumerable<SseItem<LogEntry>> StreamLogsAsync(
        LogBuffer buffer, long after, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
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
                yield return new SseItem<LogEntry>(entry) { EventId = entry.Sequence.ToString() };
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
