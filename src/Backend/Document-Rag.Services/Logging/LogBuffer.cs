namespace Document_Rag.Services.Logging;

using Document_Rag.Services.Models.Logging;

/// <summary>
/// A fixed-size ring of the newest log entries, numbered 1, 2, 3… The sequence number is the position
/// (<c>slot = (sequence - 1) % capacity</c>), so new entries overwrite the oldest and reading "everything
/// after N" is a direct copy. One semaphore makes numbering and storing a single step, so readers always
/// see entries in sequence order. It is only held for a few array operations, never for I/O.
/// </summary>
public sealed class LogBuffer : IDisposable
{
    private const int Capacity = 1000;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly LogEntry[] _slots = new LogEntry[Capacity];
    private long _latest;

    /// <summary>Sequence number of the newest entry; 0 before anything was logged.</summary>
    public long LatestSequence
    {
        get
        {
            _gate.Wait();
            try
            {
                return _latest;
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    /// <summary>
    /// Stores <paramref name="entry"/> as the newest entry, numbering it (its own Sequence is ignored).
    /// Synchronous because logging sinks call it synchronously.
    /// </summary>
    public void Append(LogEntry entry)
    {
        _gate.Wait();
        try
        {
            _latest++;
            _slots[(_latest - 1) % Capacity] = entry with { Sequence = _latest };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Entries newer than <paramref name="after"/>, oldest first. A reader that fell more than
    /// <see cref="Capacity"/> entries behind gets the oldest entries still held. A value past the
    /// newest entry comes from before an API restart, so the reader gets everything held.
    /// </summary>
    public async Task<IReadOnlyList<LogEntry>> GetEntriesAfterAsync(long after, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (after > _latest) after = 0;
            var from = Math.Max(after + 1, _latest - Capacity + 1);
            if (from > _latest) return [];

            var entries = new LogEntry[_latest - from + 1];
            for (var sequence = from; sequence <= _latest; sequence++)
                entries[sequence - from] = _slots[(sequence - 1) % Capacity];
            return entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
