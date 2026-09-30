using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Document_Rag.Services.Services.Converters;

public sealed class DocxConverter : IDocumentConverter
{
    public bool CanHandle(string extension) => extension == ".docx";

    public Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        using var document = WordprocessingDocument.Open(fileStream, false);
        var body = document.MainDocumentPart?.Document?.Body;
        if (body is null) return Task.FromResult(string.Empty);

        var paragraphs = body.Elements<Paragraph>()
            .Select(ParagraphToMarkdown)
            .Where(text => text.Length > 0);

        return Task.FromResult(string.Join("\n\n", paragraphs));
    }

    private static string ParagraphToMarkdown(Paragraph paragraph)
    {
        var text = paragraph.InnerText;
        var prefix = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value switch
        {
            "Heading1" => "# ",
            "Heading2" => "## ",
            "Heading3" => "### ",
            _ => ""
        };
        return prefix + text;
    }
}
