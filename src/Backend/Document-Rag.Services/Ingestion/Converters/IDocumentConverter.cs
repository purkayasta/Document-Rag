namespace Document_Rag.Services.Ingestion.Converters;

public interface IDocumentConverter
{
    /// <summary>Determines whether this converter can handle files with the given extension.</summary>
    bool CanHandle(string extension);

    /// <summary>Converts the given file stream to its markdown representation.</summary>
    Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default);
}
