namespace Document_Rag.Services.Logging;

using System.Collections.Concurrent;
using System.Threading.Channels;
using Document_Rag.Services.Models.Logging;

public sealed class LogBroadcaster
{
    private const int Capacity = 1000;
    private readonly ConcurrentQueue<LogEntry> _recent = new();
    private readonly ConcurrentDictionary<Guid, Channel<LogEntry>> _subscribers = new();
    private long _sequence;

    public LogEntry Publish(DateTimeOffset ts, string level, string category, string message, string? exception,
        long? sessionId, string? sessionName)
    {
        var entry = new LogEntry(Interlocked.Increment(ref _sequence), ts, level, category, message, exception, sessionId, sessionName);

        _recent.Enqueue(entry);
        while (_recent.Count > Capacity && _recent.TryDequeue(out _)) { }

        foreach (var ch in _subscribers.Values) ch.Writer.TryWrite(entry);
        return entry;
    }

    public IReadOnlyList<LogEntry> Recent() => _recent.ToArray();

    public (IReadOnlyList<LogEntry> Entries, long Cursor) Since(long since) =>
        (_recent.Where(e => e.Sequence > since).ToArray(), Interlocked.Read(ref _sequence));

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
