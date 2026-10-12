using System.Text;

namespace Document_Rag.Services.Services.Converters;

public sealed record PdfWord(string Text, double Left, double Right, double Bottom, double Top, double FontSize)
{
    public double CenterY => (Top + Bottom) / 2;
    public double CenterX => (Left + Right) / 2;
}

public sealed record PdfPageWords(double Width, IReadOnlyList<PdfWord> Words);

/// <summary>
/// Turns positioned PDF words into markdown: words become lines, lines become paragraphs in reading order,
/// and lines set noticeably larger than the body text become headings. Pure: it never touches a PDF file.
/// </summary>
public static class PdfLayout
{
    private const double HeadingSizeRatio = 1.15;
    private const double LargeHeadingRatio = 1.6;
    private const double MediumHeadingRatio = 1.35;
    private const int MaxHeadingChars = 150;
    private const double ParagraphGapRatio = 0.5;
    private const double ColumnGutterRatio = 0.03;
    private const double MinColumnShare = 0.1;

    private sealed record Line(string Text, double Top, double Bottom, double FontSize);

    private sealed class Block(int headingLevel)
    {
        public int HeadingLevel { get; } = headingLevel;
        public List<string> Lines { get; } = [];
        public double LastBottom { get; set; }
        public double FontSize { get; set; }
    }

    public static string ToMarkdown(IReadOnlyList<PdfPageWords> pages)
    {
        var bodySize = GetBodyFontSize(pages);
        var pageTexts = pages.Select(p => PageToMarkdown(p, bodySize)).Where(t => t.Length > 0);
        return string.Join("\n\n---\n\n", pageTexts);
    }

    // The font size carrying the most characters is the body text.
    private static double GetBodyFontSize(IReadOnlyList<PdfPageWords> pages) =>
        pages.SelectMany(p => p.Words)
            .GroupBy(w => Math.Round(w.FontSize, 1))
            .OrderByDescending(g => g.Sum(w => w.Text.Length))
            .Select(g => g.Key)
            .FirstOrDefault();

    private static string PageToMarkdown(PdfPageWords page, double bodySize)
    {
        var blocks = new List<string>();
        foreach (var column in SplitIntoColumns(page))
            blocks.AddRange(GroupIntoBlocks(GroupIntoLines(column), bodySize).Select(RenderBlock));
        return string.Join("\n\n", blocks);
    }

    // shortcut: only one gutter (two columns) is detected, and not when a full-width line spans it; upgrade if real PDFs need more.
    private static IEnumerable<IReadOnlyList<PdfWord>> SplitIntoColumns(PdfPageWords page)
    {
        var gutter = FindGutter(page);
        if (gutter is null) return [page.Words];

        var left = page.Words.Where(w => w.CenterX < gutter).ToList();
        var right = page.Words.Where(w => w.CenterX >= gutter).ToList();
        var minWords = page.Words.Count * MinColumnShare;
        return left.Count < minWords || right.Count < minWords ? [page.Words] : [left, right];
    }

    private static double? FindGutter(PdfPageWords page)
    {
        if (page.Words.Count == 0 || page.Width <= 0) return null;

        var from = page.Width * 0.35;
        var to = page.Width * 0.65;
        var minGap = page.Width * ColumnGutterRatio;
        var reach = from;
        double? gutter = null;
        var widest = 0.0;

        foreach (var word in page.Words.Where(w => w.Right > from && w.Left < to).OrderBy(w => w.Left))
        {
            var gap = word.Left - reach;
            if (gap >= minGap && gap > widest)
            {
                widest = gap;
                gutter = reach + gap / 2;
            }
            reach = Math.Max(reach, word.Right);
        }

        if (to - reach >= minGap && to - reach > widest) gutter = reach + (to - reach) / 2;
        return gutter;
    }

    private static List<Line> GroupIntoLines(IReadOnlyList<PdfWord> words)
    {
        var lines = new List<Line>();
        var current = new List<PdfWord>();

        foreach (var word in words.OrderByDescending(w => w.CenterY).ThenBy(w => w.Left))
        {
            if (current.Count > 0 && Math.Abs(word.CenterY - current[0].CenterY) > 0.5 * Math.Max(word.FontSize, current[0].FontSize))
            {
                lines.Add(ToLine(current));
                current = [];
            }
            current.Add(word);
        }
        if (current.Count > 0) lines.Add(ToLine(current));

        return lines;
    }

    private static Line ToLine(List<PdfWord> words) =>
        new(string.Join(' ', words.OrderBy(w => w.Left).Select(w => w.Text)),
            words.Max(w => w.Top),
            words.Min(w => w.Bottom),
            words.Max(w => w.FontSize));

    private static List<Block> GroupIntoBlocks(List<Line> lines, double bodySize)
    {
        var blocks = new List<Block>();
        Block? current = null;

        foreach (var line in lines)
        {
            var level = GetHeadingLevel(line, bodySize);
            var gap = current is null ? 0 : current.LastBottom - line.Top;
            var continues = current is not null
                && current.HeadingLevel == level
                && gap <= ParagraphGapRatio * Math.Max(line.FontSize, 1);

            if (!continues)
            {
                current = new Block(level);
                blocks.Add(current);
            }
            current!.Lines.Add(line.Text);
            current.LastBottom = line.Bottom;
            current.FontSize = line.FontSize;
        }

        return blocks;
    }

    // 0 = body text; 1-3 = markdown heading level.
    private static int GetHeadingLevel(Line line, double bodySize)
    {
        if (bodySize <= 0 || line.Text.Length > MaxHeadingChars) return 0;

        var ratio = line.FontSize / bodySize;
        return ratio switch
        {
            >= LargeHeadingRatio => 1,
            >= MediumHeadingRatio => 2,
            >= HeadingSizeRatio => 3,
            _ => 0
        };
    }

    private static string RenderBlock(Block block)
    {
        var text = string.Join(' ', block.Lines);
        return block.HeadingLevel == 0 ? text : new StringBuilder().Append('#', block.HeadingLevel).Append(' ').Append(text).ToString();
    }
}
