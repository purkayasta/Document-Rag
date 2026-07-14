namespace Document_Rag.Services.Logging;

using System.Collections.Concurrent;
using System.Threading.Channels;

// In-memory fan-out: a bounded recent-buffer (for backfill + polling) plus live per-subscriber channels.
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
        (_recent.Where(e => e.Sequence > since).ToArray(), Interlocked.Read(ref _sequence));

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
