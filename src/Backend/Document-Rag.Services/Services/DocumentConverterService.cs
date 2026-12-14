using Microsoft.Extensions.Logging;
using Document_Rag.Services.Services.Converters;
using Document_Rag.Services.Services.Exceptions;

namespace Document_Rag.Services.Services;

public sealed class DocumentConverterService(IEnumerable<IDocumentConverter> converters, ILogger<DocumentConverterService> logger)
{
    public async Task<string> ConvertToMarkdownAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var converter = converters.FirstOrDefault(c => c.CanHandle(extension))
            ?? throw new NotSupportedException($"No converter for extension '{extension}'.");

        try
        {
            return await converter.ConvertToMarkdownAsync(fileStream, fileName, cancellationToken);
        }
        catch (Exception ex) when (ex is not NotSupportedException)
        {
            logger.LogError(ex, "Failed to parse {FileName}", fileName);
            throw new DocumentConversionException($"Failed to parse '{fileName}'.", ex);
        }
    }
}
