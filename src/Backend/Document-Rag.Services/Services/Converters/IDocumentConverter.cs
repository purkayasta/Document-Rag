namespace Document_Rag.Services.Services.Converters;

public interface IDocumentConverter
{
    bool CanHandle(string extension);
    Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName);
}
