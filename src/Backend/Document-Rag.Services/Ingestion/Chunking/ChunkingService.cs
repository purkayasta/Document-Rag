using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Models.Ingestion;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Ingestion.Chunking;

public interface IChunkingService
{
    /// <summary>Splits markdown content into retrieval-sized chunks that follow the document's structure.</summary>
    Task<IReadOnlyList<Chunk>> ChunkAsync(string markdown, CancellationToken cancellationToken = default);
}

public sealed class ChunkingService(
    IOptions<RagOptions> ragOptions,
    ILogger<ChunkingService> logger) : IChunkingService
{
    private readonly RagOptions options = ragOptions.Value;

    public Task<IReadOnlyList<Chunk>> ChunkAsync(string markdown, CancellationToken cancellationToken = default)
    {
        var blocks = MarkdownBlockParser.Parse(markdown);
        var chunks = ChunkPacker.Pack(blocks, options.MinChunkChars, options.MaxChunkChars);

        logger.LogDebug("Chunked {BlockCount} blocks into {ChunkCount} chunks", blocks.Count, chunks.Count);
        return Task.FromResult(chunks);
    }
}
