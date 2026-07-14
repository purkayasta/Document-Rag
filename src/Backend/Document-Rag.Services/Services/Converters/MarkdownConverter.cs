namespace Document_Rag.Services.Services.Converters;

public class MarkdownConverter : IDocumentConverter
{
    public bool CanHandle(string extension) => extension == ".md";

    public async Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName)
    {
        using var reader = new StreamReader(fileStream);
        return await reader.ReadToEndAsync();
    }
}
