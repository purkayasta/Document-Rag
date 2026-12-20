using UglyToad.PdfPig;
using Document_Rag.Services.Models.Ingestion;

namespace Document_Rag.Services.Ingestion.Converters;

public sealed class PdfConverter : IDocumentConverter
{
    public bool CanHandle(string extension) => extension == ".pdf";

    public Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        using var document = PdfDocument.Open(fileStream);

        var pages = document.GetPages()
            .Select(page => new PdfPageWords(page.Width, [.. page.GetWords()
                .Where(w => w.Letters.Count > 0)
                .Select(w => new PdfWord(
                    w.Text,
                    w.BoundingBox.Left,
                    w.BoundingBox.Right,
                    w.BoundingBox.Bottom,
                    w.BoundingBox.Top,
                    w.Letters.Max(l => l.PointSize)))]))
            .ToList();

        return Task.FromResult(PdfLayout.ToMarkdown(pages));
    }
}
