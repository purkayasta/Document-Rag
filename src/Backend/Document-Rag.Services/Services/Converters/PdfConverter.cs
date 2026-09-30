using System.Text;
using UglyToad.PdfPig;

namespace Document_Rag.Services.Services.Converters;

public sealed class PdfConverter : IDocumentConverter
{
    public bool CanHandle(string extension) => extension == ".pdf";

    public Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(fileName).AppendLine();

        using var document = PdfDocument.Open(fileStream);
        var first = true;
        foreach (var page in document.GetPages())
        {
            if (!first) sb.AppendLine().AppendLine("---").AppendLine();
            first = false;

            var text = string.Join(' ', page.GetWords().Select(w => w.Text));
            sb.AppendLine(text);
        }

        return Task.FromResult(sb.ToString());
    }
}
