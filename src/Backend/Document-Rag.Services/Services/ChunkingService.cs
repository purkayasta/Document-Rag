using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public interface IChunkingService
{
    Task<IReadOnlyList<string>> ChunkAsync(string markdown);
}

// Semantic chunking: markdown headers are hard section boundaries; within a section, sentences are
// grouped by topic (breakpoints = high cosine distance between consecutive sentence embeddings).
// See Plan/phase-2 §2.2 and the overview's "Chunking Strategy".
public partial class ChunkingService(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IOptions<RagOptions> ragOptions,
    ILogger<ChunkingService> logger) : IChunkingService
{
    private const int EmbeddingBatchSize = 5;
    private readonly RagOptions options = ragOptions.Value;

    public async Task<IReadOnlyList<string>> ChunkAsync(string markdown)
    {
        var chunks = new List<string>();

        foreach (var section in SplitIntoSections(markdown))
        {
            var sentences = SplitIntoSentences(section);
            if (sentences.Count == 0) continue;

            // 1–2 sentences → no meaningful breakpoints; emit as a single chunk without embedding.
            if (sentences.Count <= 2)
            {
                chunks.Add(string.Join(' ', sentences));
                continue;
            }

            var distances = await ConsecutiveDistancesAsync(sentences);
            var cutoff = Percentile(distances, options.BreakpointPercentile);

            var candidates = GroupByBreakpoints(sentences, distances, cutoff);
            var merged = MergeUndersized(candidates);
            var sized = ForceSplitOversized(merged);

            chunks.AddRange(ApplyOverlap(sized));
        }

        logger.LogDebug("Chunked into {ChunkCount} chunks", chunks.Count);
        return chunks;
    }

    // ── Step 1: structural split on markdown headers (never merge across a header) ──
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

    // ── Step 2: sentence split (good enough, just consistent) ──
    private static List<string> SplitIntoSentences(string section) =>
        SentenceBoundary().Split(section)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

    // ── Step 3–4: embed every sentence (batched), then cosine distance between consecutive pairs ──
    private async Task<float[]> ConsecutiveDistancesAsync(List<string> sentences)
    {
        var vectors = new List<ReadOnlyMemory<float>>(sentences.Count);
        foreach (var batch in sentences.Chunk(EmbeddingBatchSize))
        {
            var embeddings = await embeddingGenerator.GenerateAsync(batch.ToList());
            for (var i = 0; i < batch.Length; i++)
                vectors.Add(embeddings[i].Vector);
        }

        var distances = new float[sentences.Count - 1];
        for (var i = 0; i < distances.Length; i++)
            distances[i] = CosineDistance(vectors[i].Span, vectors[i + 1].Span);
        return distances;
    }

    // ── Step 5: sentences between breakpoints become one candidate chunk ──
    private static List<List<string>> GroupByBreakpoints(List<string> sentences, float[] distances, float cutoff)
    {
        var candidates = new List<List<string>>();
        var current = new List<string>();

        for (var i = 0; i < sentences.Count; i++)
        {
            current.Add(sentences[i]);
            var isBreakpoint = i < distances.Length && distances[i] >= cutoff;
            if (isBreakpoint || i == sentences.Count - 1)
            {
                candidates.Add(current);
                current = [];
            }
        }
        return candidates;
    }

    // ── Step 6a: merge candidates below MinChunkChars into a neighbor ──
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

    // ── Step 6b: force-split candidates above MaxChunkChars at the nearest sentence boundary ──
    private List<List<string>> ForceSplitOversized(List<List<string>> chunks)
    {
        var sized = new List<List<string>>();
        foreach (var chunk in chunks)
        {
            if (CharCount(chunk) <= options.MaxChunkChars)
            {
                sized.Add(chunk);
                continue;
            }

            var piece = new List<string>();
            foreach (var sentence in chunk)
            {
                if (piece.Count > 0 && CharCount(piece) + sentence.Length + 1 > options.MaxChunkChars)
                {
                    sized.Add(piece);
                    piece = [];
                }
                piece.Add(sentence);
            }
            if (piece.Count > 0) sized.Add(piece);
        }
        return sized;
    }

    // ── Step 7: carry the previous chunk's last sentence into the next (within a section) ──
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
        sentences.Sum(s => s.Length) + Math.Max(0, sentences.Count - 1); // + joining spaces

    private static float Percentile(float[] values, double percentile)
    {
        if (values.Length == 0) return float.MaxValue; // no pairs → no breakpoints
        var sorted = values.OrderBy(v => v).ToArray();
        var rank = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
    }

    private static float CosineDistance(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        float dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        var denom = MathF.Sqrt(normA) * MathF.Sqrt(normB);
        return denom == 0 ? 1f : 1f - dot / denom;
    }

    [GeneratedRegex(@"^#{1,3} ")]
    private static partial Regex HeaderLine();

    [GeneratedRegex(@"(?<=[.!?])\s+|\n+")]
    private static partial Regex SentenceBoundary();
}
