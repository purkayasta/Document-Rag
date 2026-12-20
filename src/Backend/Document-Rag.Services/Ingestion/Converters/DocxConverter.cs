using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Document_Rag.Services.Ingestion.Converters;

public sealed partial class DocxConverter : IDocumentConverter
{
    public bool CanHandle(string extension) => extension == ".docx";

    public Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        using var document = WordprocessingDocument.Open(fileStream, false);
        var body = document.MainDocumentPart?.Document?.Body;
        if (body is null) return Task.FromResult(string.Empty);

        var blocks = body.ChildElements
            .Select(element => element switch
            {
                Paragraph paragraph => ParagraphToMarkdown(paragraph),
                Table table => TableToMarkdown(table),
                _ => string.Empty
            })
            .Where(text => text.Length > 0);

        return Task.FromResult(string.Join("\n\n", blocks));
    }

    private static string ParagraphToMarkdown(Paragraph paragraph)
    {
        var text = paragraph.InnerText.Trim();
        if (text.Length == 0) return string.Empty;

        var style = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        if (style is not null && HeadingStyle().Match(style) is { Success: true } heading)
            return new string('#', int.Parse(heading.Groups[1].Value)) + " " + text;
        if (string.Equals(style, "Title", StringComparison.OrdinalIgnoreCase))
            return "# " + text;

        return paragraph.ParagraphProperties?.NumberingProperties is not null ? "- " + text : text;
    }

    private static string TableToMarkdown(Table table)
    {
        var rows = table.Elements<TableRow>()
            .Select(row => row.Elements<TableCell>().Select(CellText).ToList())
            .Where(cells => cells.Count > 0)
            .ToList();
        if (rows.Count == 0) return string.Empty;

        var columns = rows.Max(r => r.Count);
        var sb = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
        {
            sb.Append("| ").AppendJoin(" | ", rows[i].Concat(Enumerable.Repeat(string.Empty, columns - rows[i].Count))).AppendLine(" |");
            if (i == 0) sb.Append("| ").AppendJoin(" | ", Enumerable.Repeat("---", columns)).AppendLine(" |");
        }
        return sb.ToString().TrimEnd();
    }

    private static string CellText(TableCell cell) =>
        cell.InnerText.ReplaceLineEndings(" ").Replace("|", "\\|").Trim();

    [GeneratedRegex("^Heading([1-6])$", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingStyle();
}
