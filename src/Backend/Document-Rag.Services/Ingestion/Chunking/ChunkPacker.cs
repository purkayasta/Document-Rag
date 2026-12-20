using System.Text.RegularExpressions;
using Document_Rag.Services.Models.Ingestion;

namespace Document_Rag.Services.Ingestion.Chunking;

/// <summary>
/// Packs parsed markdown blocks into chunks between a minimum and maximum size, keeping the heading path
/// of each section. Pure: sizes are passed in, nothing is read from configuration.
/// </summary>
public static partial class ChunkPacker
{
    private const string BlockSeparator = "\n\n";
    private const string PathSeparator = " > ";
    private const int OverlapDivisor = 5;

    private sealed record Section(IReadOnlyList<string> Path, List<MarkdownBlock> Blocks);
    private sealed record PathedText(IReadOnlyList<string> Path, string Text);

    public static IReadOnlyList<Chunk> Pack(IReadOnlyList<MarkdownBlock> blocks, int minChars, int maxChars)
    {
        if (blocks.Count == 0) return [];

        var whole = string.Join(BlockSeparator, blocks.Select(b => b.Text));
        if (whole.Length <= maxChars) return [new Chunk(null, whole)];

        var chunks = SplitIntoSections(blocks).SelectMany(s => PackSection(s, maxChars)).ToList();
        return [.. MergeUndersized(chunks, minChars, maxChars)
            .Select(c => new Chunk(c.Path.Count == 0 ? null : string.Join(PathSeparator, c.Path), c.Text))];
    }

    private static List<Section> SplitIntoSections(IReadOnlyList<MarkdownBlock> blocks)
    {
        var sections = new List<Section>();
        var headings = new List<(int Level, string Title)>();
        var current = new Section([], []);

        foreach (var block in blocks)
        {
            if (block.Kind == MarkdownBlockKind.Heading)
            {
                if (current.Blocks.Count > 0) sections.Add(current);

                headings.RemoveAll(h => h.Level >= block.HeadingLevel);
                headings.Add((block.HeadingLevel, HeadingTitle(block.Text)));
                current = new Section([.. headings.Select(h => h.Title)], []);
            }
            current.Blocks.Add(block);
        }
        if (current.Blocks.Count > 0) sections.Add(current);

        return sections;
    }

    private static string HeadingTitle(string headingLine) => headingLine.Trim('#', ' ', '\t');

    private static List<PathedText> PackSection(Section section, int maxChars)
    {
        var units = section.Blocks.SelectMany(b => SplitBlock(b, maxChars)).ToList();
        var chunks = new List<PathedText>();
        var current = new List<string>();
        var length = 0;

        foreach (var unit in units)
        {
            if (current.Count > 0 && length + BlockSeparator.Length + unit.Length > maxChars)
            {
                chunks.Add(new PathedText(section.Path, string.Join(BlockSeparator, current)));
                current = StartWithOverlap(current[^1], unit, maxChars);
                length = current.Sum(u => u.Length) + (current.Count > 0 ? (current.Count - 1) * BlockSeparator.Length : 0);
            }
            length += current.Count > 0 ? BlockSeparator.Length + unit.Length : unit.Length;
            current.Add(unit);
        }
        if (current.Count > 0) chunks.Add(new PathedText(section.Path, string.Join(BlockSeparator, current)));

        return chunks;
    }

    // Carries the previous chunk's last unit into the next one when it is short and the pair still fits.
    private static List<string> StartWithOverlap(string previousLastUnit, string nextUnit, int maxChars) =>
        previousLastUnit.Length <= maxChars / OverlapDivisor
        && previousLastUnit.Length + BlockSeparator.Length + nextUnit.Length <= maxChars
            ? [previousLastUnit]
            : [];

    private static List<PathedText> MergeUndersized(List<PathedText> chunks, int minChars, int maxChars)
    {
        var merged = new List<PathedText>();
        PathedText? buffer = null;

        foreach (var chunk in chunks)
        {
            if (buffer is null) { buffer = chunk; continue; }

            if (buffer.Text.Length < minChars && Fits(buffer, chunk, maxChars))
                buffer = Combine(buffer, chunk);
            else
            {
                merged.Add(buffer);
                buffer = chunk;
            }
        }

        if (buffer is null) return merged;

        if (buffer.Text.Length < minChars && merged.Count > 0 && Fits(merged[^1], buffer, maxChars))
            merged[^1] = Combine(merged[^1], buffer);
        else
            merged.Add(buffer);

        return merged;
    }

    private static bool Fits(PathedText a, PathedText b, int maxChars) =>
        a.Text.Length + BlockSeparator.Length + b.Text.Length <= maxChars;

    // The merged chunk spans two sections, so it keeps only the heading path they share.
    private static PathedText Combine(PathedText a, PathedText b) =>
        new([.. a.Path.Zip(b.Path).TakeWhile(p => p.First == p.Second).Select(p => p.First)],
            a.Text + BlockSeparator + b.Text);

    // Splits a block only when it alone exceeds maxChars, never mid-row, mid-item or mid-fence.
    private static IEnumerable<string> SplitBlock(MarkdownBlock block, int maxChars)
    {
        if (block.Text.Length <= maxChars) return [block.Text];

        return block.Kind switch
        {
            MarkdownBlockKind.Paragraph => PackPieces(SentenceBoundary().Split(block.Text), " ", maxChars),
            MarkdownBlockKind.List => PackPieces(block.Lines, "\n", maxChars),
            MarkdownBlockKind.Table when block.Lines.Count > 2 =>
                PackPieces(block.Lines.Skip(2), "\n", maxChars, prefix: block.Lines[0] + "\n" + block.Lines[1] + "\n"),
            MarkdownBlockKind.Code when block.Lines.Count > 2 => SplitCode(block, maxChars),
            _ => PackPieces(block.Lines, "\n", maxChars)
        };
    }

    private static IEnumerable<string> SplitCode(MarkdownBlock block, int maxChars)
    {
        var closed = FenceLine().IsMatch(block.Lines[^1]);
        var body = block.Lines.Skip(1).Take(block.Lines.Count - (closed ? 2 : 1));
        var close = closed ? block.Lines[^1] : "```";
        return PackPieces(body, "\n", maxChars, prefix: block.Lines[0] + "\n", suffix: "\n" + close);
    }

    // Greedily groups pieces into strings of at most maxChars (prefix and suffix included); a piece larger
    // than the budget is cut at the budget.
    private static IEnumerable<string> PackPieces(IEnumerable<string> pieces, string separator, int maxChars,
        string prefix = "", string suffix = "")
    {
        var budget = Math.Max(1, maxChars - prefix.Length - suffix.Length);
        var group = new List<string>();
        var length = 0;

        foreach (var piece in pieces.Select(p => p.Trim()).Where(p => p.Length > 0).SelectMany(p => Cut(p, budget)))
        {
            if (group.Count > 0 && length + separator.Length + piece.Length > budget)
            {
                yield return prefix + string.Join(separator, group) + suffix;
                group.Clear();
                length = 0;
            }
            length += group.Count > 0 ? separator.Length + piece.Length : piece.Length;
            group.Add(piece);
        }
        if (group.Count > 0) yield return prefix + string.Join(separator, group) + suffix;
    }

    private static IEnumerable<string> Cut(string text, int size)
    {
        for (var start = 0; start < text.Length; start += size)
            yield return text.Substring(start, Math.Min(size, text.Length - start));
    }

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceBoundary();

    [GeneratedRegex(@"^\s*(`{3,}|~{3,})\s*$")]
    private static partial Regex FenceLine();
}
