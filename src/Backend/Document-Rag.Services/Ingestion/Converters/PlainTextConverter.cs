namespace Document_Rag.Services.Ingestion.Converters;

public sealed class PlainTextConverter : IDocumentConverter
{
    public bool CanHandle(string extension) => extension == ".txt";

    public async Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(fileStream);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
