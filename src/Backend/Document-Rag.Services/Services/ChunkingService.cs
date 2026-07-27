using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public interface IChunkingService
{
    /// <summary>Splits markdown content into retrieval-sized chunks.</summary>
    Task<IReadOnlyList<string>> ChunkAsync(string markdown, CancellationToken cancellationToken = default);
}

public partial class ChunkingService(
    IOptions<RagOptions> ragOptions,
    ILogger<ChunkingService> logger) : IChunkingService
{
    private readonly RagOptions options = ragOptions.Value;

    public Task<IReadOnlyList<string>> ChunkAsync(string markdown, CancellationToken cancellationToken = default)
    {
        var chunks = new List<string>();

        foreach (var section in SplitIntoSections(markdown))
        {
            var sentences = SplitIntoSentences(section);
            if (sentences.Count == 0) continue;

            var candidates = GroupBySize(sentences);
            var merged = MergeUndersized(candidates);

            chunks.AddRange(ApplyOverlap(merged));
        }

        logger.LogDebug("Chunked into {ChunkCount} chunks", chunks.Count);
        return Task.FromResult<IReadOnlyList<string>>(chunks);
    }

    private static IEnumerable<string> SplitIntoSections(string markdown)
    {
        var sections = new List<string>();
        var current = new List<string>();

        foreach (var line in markdown.Split('\n'))
        {
            if (HeaderLine().IsMatch(line) && current.Count > 0)
            {
                sections.Add(string.Join('\n', current));
                current.Clear();
            }
            current.Add(line);
        }
        if (current.Count > 0) sections.Add(string.Join('\n', current));

        return sections;
    }

    private static List<string> SplitIntoSentences(string section) =>
        SentenceBoundary().Split(section)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

    private List<List<string>> GroupBySize(List<string> sentences)
    {
        var candidates = new List<List<string>>();
        var current = new List<string>();

        foreach (var sentence in sentences)
        {
            if (current.Count > 0 && CharCount(current) + sentence.Length + 1 > options.MaxChunkChars)
            {
                candidates.Add(current);
                current = [];
            }
            current.Add(sentence);
        }
        if (current.Count > 0) candidates.Add(current);

        return candidates;
    }

    private List<List<string>> MergeUndersized(List<List<string>> candidates)
    {
        var merged = new List<List<string>>();
        var buffer = new List<string>();

        foreach (var candidate in candidates)
        {
            buffer.AddRange(candidate);
            if (CharCount(buffer) >= options.MinChunkChars)
            {
                merged.Add(buffer);
                buffer = [];
            }
        }
        if (buffer.Count > 0)
        {
            if (merged.Count > 0) merged[^1].AddRange(buffer);
            else merged.Add(buffer);
        }
        return merged;
    }

    private static List<string> ApplyOverlap(List<List<string>> chunks)
    {
        var result = new List<string>(chunks.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            var text = string.Join(' ', chunks[i]);
            if (i > 0) text = chunks[i - 1][^1] + ' ' + text;
            result.Add(text);
        }
        return result;
    }

    private static int CharCount(List<string> sentences) =>
        sentences.Sum(s => s.Length) + Math.Max(0, sentences.Count - 1);

    [GeneratedRegex(@"^#{1,3} ")]
    private static partial Regex HeaderLine();

    [GeneratedRegex(@"(?<=[.!?])\s+|\n+")]
    private static partial Regex SentenceBoundary();
}
