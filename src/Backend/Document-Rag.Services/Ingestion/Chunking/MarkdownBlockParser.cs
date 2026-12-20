using System.Text.RegularExpressions;
using Document_Rag.Services.Models.Ingestion;

namespace Document_Rag.Services.Ingestion.Chunking;

/// <summary>Splits markdown into structural blocks. Pure: no I/O, no options.</summary>
public static partial class MarkdownBlockParser
{
    public static IReadOnlyList<MarkdownBlock> Parse(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = new List<MarkdownBlock>();
        var i = 0;

        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || ThematicBreak().IsMatch(line)) { i++; continue; }

            if (FenceStart().Match(line) is { Success: true } fence)
                blocks.Add(ReadCode(lines, ref i, fence.Groups[1].Value));
            else if (HeadingLine().Match(line) is { Success: true } heading)
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Heading, [line.Trim()], heading.Groups[1].Length));
                i++;
            }
            else if (IsTableLine(line))
                blocks.Add(ReadWhile(lines, ref i, MarkdownBlockKind.Table, IsTableLine));
            else if (ListItem().IsMatch(line))
                blocks.Add(ReadList(lines, ref i));
            else
                blocks.Add(ReadParagraph(lines, ref i));
        }

        return blocks;
    }

    private static MarkdownBlock ReadCode(string[] lines, ref int i, string marker)
    {
        var code = new List<string> { lines[i++] };
        while (i < lines.Length)
        {
            var line = lines[i++];
            code.Add(line);
            if (line.TrimStart().StartsWith(marker, StringComparison.Ordinal)) break;
        }
        return new MarkdownBlock(MarkdownBlockKind.Code, code);
    }

    private static MarkdownBlock ReadWhile(string[] lines, ref int i, MarkdownBlockKind kind, Func<string, bool> belongs)
    {
        var block = new List<string>();
        while (i < lines.Length && belongs(lines[i])) block.Add(lines[i++]);
        return new MarkdownBlock(kind, block);
    }

    private static MarkdownBlock ReadList(string[] lines, ref int i)
    {
        var items = new List<string>();
        while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
        {
            // An indented line that is not itself an item continues the previous item.
            if (items.Count > 0 && !ListItem().IsMatch(lines[i]) && char.IsWhiteSpace(lines[i][0]))
                items[^1] += "\n" + lines[i];
            else if (ListItem().IsMatch(lines[i]))
                items.Add(lines[i]);
            else
                break;
            i++;
        }
        return new MarkdownBlock(MarkdownBlockKind.List, items);
    }

    private static MarkdownBlock ReadParagraph(string[] lines, ref int i)
    {
        var block = new List<string>();
        while (i < lines.Length && !StartsOtherBlock(lines[i])) block.Add(lines[i++].Trim());
        // A first line that already looks like another block never reaches here, so block is never empty.
        return new MarkdownBlock(MarkdownBlockKind.Paragraph, [string.Join('\n', block)]);
    }

    private static bool StartsOtherBlock(string line) =>
        string.IsNullOrWhiteSpace(line) || ThematicBreak().IsMatch(line) || FenceStart().IsMatch(line)
        || HeadingLine().IsMatch(line) || IsTableLine(line) || ListItem().IsMatch(line);

    private static bool IsTableLine(string line) => line.TrimStart().StartsWith('|');

    [GeneratedRegex(@"^\s*(`{3,}|~{3,})")]
    private static partial Regex FenceStart();

    [GeneratedRegex(@"^(#{1,6})\s+\S")]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"^\s*([-*+]|\d+[.)])\s+\S")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\s*([-*_])(\s*\1){2,}\s*$")]
    private static partial Regex ThematicBreak();
}
