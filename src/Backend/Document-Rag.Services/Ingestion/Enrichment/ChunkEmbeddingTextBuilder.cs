using System.Text;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Infrastructure.Entities;
using Document_Rag.Services.Models.Ingestion;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Ingestion.Enrichment;

/// <summary>Builds the text that is embedded for a chunk: document context first, then the chunk itself.</summary>
public sealed class ChunkEmbeddingTextBuilder(IOptions<AiOptions> aiOptions)
{
    public string Build(string fileName, string? summary, Chunk chunk)
    {
        var sb = new StringBuilder(aiOptions.Value.EmbeddingDocumentPrefix);
        sb.Append("Document: ").AppendLine(fileName);
        if (!string.IsNullOrWhiteSpace(summary)) sb.Append("Summary: ").AppendLine(summary);
        if (!string.IsNullOrWhiteSpace(chunk.HeadingPath)) sb.Append("Section: ").AppendLine(chunk.HeadingPath);
        sb.AppendLine().Append(chunk.Text);
        return sb.ToString();
    }
}
