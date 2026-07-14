using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Pgvector;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;
using Document_Rag.Services.Services.Exceptions;
using Document_Rag.Services.Services.Helpers;

namespace Document_Rag.Services.Services;

// Core ingestion orchestrator: hash → dedup → convert → store → chunk → embed → tag.
public class DocumentIngestionService(
    AppDbContext db,
    DocumentConverterService converterService,
    IChunkingService chunkingService,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IFileStorageService fileStorage,
    TagGenerationService tagGenerationService,
    ILogger<DocumentIngestionService> logger)
{
    private const int EmbeddingBatchSize = 5;

    public async Task<Document> IngestAsync(Stream fileStream, string fileName)
    {
        // Buffer once — hashing, conversion, and storage each need their own read of the bytes.
        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer);
        var bytes = buffer.ToArray();

        logger.LogInformation("Ingesting {FileName} ({Bytes} bytes)", fileName, bytes.Length);

        // 1. Compute hash
        var hash = FileHasher.ComputeSha256(new MemoryStream(bytes));

        // 2. Guard: exact duplicate — same content, nothing new to index
        if (await db.Documents.AnyAsync(d => d.ContentHash == hash))
            throw new DuplicateDocumentException("This document is already indexed.");

        // 3. Same filename, different content — auto-replace
        var existing = await db.Documents.FirstOrDefaultAsync(d => d.FileName == fileName);
        if (existing is not null)
        {
            fileStorage.Delete(existing.StoredPath);
            db.Documents.Remove(existing);      // cascade deletes all its DocumentChunks
            await db.SaveChangesAsync();
        }

        // 4. Convert to markdown (converter chosen by extension internally)
        var markdown = await converterService.ConvertToMarkdownAsync(new MemoryStream(bytes), fileName);

        // 5. Save file to disk
        var storedPath = await fileStorage.SaveAsync(bytes, fileName, hash);

        // 6. Save Document entity
        var document = new Document
        {
            FileName = fileName,
            StoredPath = storedPath,
            ContentHash = hash,
            MarkdownContent = markdown
        };
        db.Documents.Add(document);
        await db.SaveChangesAsync();

        // 7. Chunk semantically (embeds every sentence internally to find topic breakpoints)
        var chunks = await chunkingService.ChunkAsync(markdown);

        // 8. Re-embed each finished chunk in batches
        var allChunks = new List<DocumentChunk>();
        foreach (var batch in chunks.Chunk(EmbeddingBatchSize))
        {
            var embeddings = await embeddingGenerator.GenerateAsync(batch.ToList());
            for (var i = 0; i < batch.Length; i++)
            {
                allChunks.Add(new DocumentChunk
                {
                    DocumentId = document.Id,
                    ChunkIndex = allChunks.Count,
                    Content = batch[i],
                    Embedding = new Vector(embeddings[i].Vector.ToArray())
                });
            }
        }

        // 9. Bulk insert chunks
        db.DocumentChunks.AddRange(allChunks);
        await db.SaveChangesAsync();

        logger.LogInformation("Indexed {FileName}: {ChunkCount} chunks", fileName, allChunks.Count);

        // 10. Generate tags + centroid embedding, write back to Document row (non-critical)
        try
        {
            var (tags, centroid) = await tagGenerationService.GenerateAsync(markdown);
            if (tags.Count > 0)
            {
                document.Tags = tags;
                document.TagsEmbedding = centroid;
                await db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Tag generation failed for {FileName}; document indexed without tags.", fileName);
        }

        return document;
    }
}
