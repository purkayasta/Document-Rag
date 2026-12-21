using Document_Rag.Services.Logging;
using Document_Rag.Services.Models.Logging;

namespace Document_Rag.Tests;

public sealed class LogBufferTests
{
    /// <summary>Matches LogBuffer's private capacity.</summary>
    private const int Capacity = 1000;

    private static LogEntry Entry(string message, int second = 0) =>
        new(0, DateTimeOffset.UnixEpoch.AddSeconds(second), "Information", "Test", message,
            [new LogSegment(message)], new Dictionary<string, string>(), null, null, null);

    private static void AppendMessages(LogBuffer buffer, int count)
    {
        for (var i = 1; i <= count; i++)
            buffer.Append(Entry($"m{i}", i));
    }

    private static Task<IReadOnlyList<LogEntry>> GetEntriesAfter(LogBuffer buffer, long after) =>
        buffer.GetEntriesAfterAsync(after, TestContext.Current.CancellationToken);

    [Fact]
    public async Task GetEntriesAfter_EmptyBuffer_ReturnsNothing()
    {
        using var buffer = new LogBuffer();

        Assert.Equal(0, buffer.LatestSequence);
        Assert.Empty(await GetEntriesAfter(buffer, 0));
    }

    [Fact]
    public async Task Append_NumbersEntriesFromOneInOrder()
    {
        using var buffer = new LogBuffer();
        AppendMessages(buffer, 3);

        var entries = await GetEntriesAfter(buffer, 0);

        Assert.Equal(3, buffer.LatestSequence);
        Assert.Equal([1L, 2L, 3L], entries.Select(e => e.Sequence));
        Assert.Equal(["m1", "m2", "m3"], entries.Select(e => e.Message));
    }

    [Fact]
    public async Task Append_IgnoresTheEntrysOwnSequence()
    {
        using var buffer = new LogBuffer();
        buffer.Append(Entry("a") with { Sequence = 42 });

        var entry = Assert.Single(await GetEntriesAfter(buffer, 0));

        Assert.Equal(1, entry.Sequence);
    }

    [Fact]
    public async Task GetEntriesAfter_Sequence_ReturnsOnlyNewerEntries()
    {
        using var buffer = new LogBuffer();
        AppendMessages(buffer, 5);

        var entries = await GetEntriesAfter(buffer, 3);

        Assert.Equal([4L, 5L], entries.Select(e => e.Sequence));
    }

    [Fact]
    public async Task GetEntriesAfter_CaughtUp_ReturnsNothing()
    {
        using var buffer = new LogBuffer();
        AppendMessages(buffer, 5);

        Assert.Empty(await GetEntriesAfter(buffer, 5));
    }

    [Fact]
    public async Task GetEntriesAfter_ReaderFellBehindCapacity_ReturnsOldestEntriesStillHeld()
    {
        using var buffer = new LogBuffer();
        AppendMessages(buffer, Capacity + 5);

        var entries = await GetEntriesAfter(buffer, 0);

        Assert.Equal(Capacity, entries.Count);
        Assert.Equal(6, entries[0].Sequence);
        Assert.Equal("m6", entries[0].Message);
        Assert.Equal(Capacity + 5, entries[^1].Sequence);
    }

    [Fact]
    public async Task GetEntriesAfter_ResumePointPastNewest_ReturnsEverythingHeld()
    {
        // A reconnect carrying a sequence from before an API restart: the new numbering is lower.
        using var buffer = new LogBuffer();
        AppendMessages(buffer, 3);

        var entries = await GetEntriesAfter(buffer, 500);

        Assert.Equal([1L, 2L, 3L], entries.Select(e => e.Sequence));
    }

    [Fact]
    public async Task Append_FromManyThreads_KeepsSequencesUniqueAndContiguous()
    {
        using var buffer = new LogBuffer();
        const int count = 500;

        Parallel.For(1, count + 1, i => buffer.Append(Entry($"m{i}")));
        var entries = await GetEntriesAfter(buffer, 0);

        Assert.Equal(Enumerable.Range(1, count).Select(i => (long)i), entries.Select(e => e.Sequence));
        Assert.Equal(count, entries.Select(e => e.Message).Distinct().Count());
    }
}
