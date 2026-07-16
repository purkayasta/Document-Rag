using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Pgvector;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;
using Document_Rag.Services.Services.Exceptions;
using Document_Rag.Services.Services.Helpers;

namespace Document_Rag.Services.Services;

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

    public async Task<Document> AcceptAsync(Stream fileStream, string fileName)
    {
        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer);
        var bytes = buffer.ToArray();

        logger.LogInformation("Accepting {FileName} ({Bytes} bytes)", fileName, bytes.Length);

        var hash = FileHasher.ComputeSha256(new MemoryStream(bytes));

        if (await db.Documents.AnyAsync(d => d.ContentHash == hash))
            throw new DuplicateDocumentException("This document is already indexed.");

        var existing = await db.Documents.FirstOrDefaultAsync(d => d.FileName == fileName);
        if (existing is not null)
        {
            fileStorage.Delete(existing.StoredPath);
            db.Documents.Remove(existing);
            await db.SaveChangesAsync();
        }

        var storedPath = await fileStorage.SaveAsync(bytes, fileName, hash);

        var document = new Document
        {
            FileName = fileName,
            StoredPath = storedPath,
            ContentHash = hash,
            MarkdownContent = string.Empty,
            Status = DocumentStatus.Pending
        };
        db.Documents.Add(document);
        await db.SaveChangesAsync();

        return document;
    }

    public async Task<bool> ProcessAsync(long documentId)
    {
        var document = await db.Documents.FindAsync(documentId);
        if (document is null)
        {
            logger.LogWarning("Processing skipped: document {DocumentId} not found", documentId);
            return false;
        }

        document.Status = DocumentStatus.Processing;
        await db.SaveChangesAsync();

        try
        {
            var bytes = await fileStorage.ReadAsync(document.StoredPath);
            var markdown = await converterService.ConvertToMarkdownAsync(new MemoryStream(bytes), document.FileName);
            document.MarkdownContent = markdown;

            var chunks = await chunkingService.ChunkAsync(markdown);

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

            db.DocumentChunks.AddRange(allChunks);
            await db.SaveChangesAsync();

            logger.LogInformation("Indexed {FileName}: {ChunkCount} chunks", document.FileName, allChunks.Count);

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
                logger.LogWarning(ex, "Tag generation failed for {FileName}; document indexed without tags.", document.FileName);
            }

            document.Status = DocumentStatus.Completed;
            document.ProcessedAt = DateTime.UtcNow;
            document.Error = null;
            await db.SaveChangesAsync();
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Processing failed for document {DocumentId} ({FileName})", documentId, document.FileName);
            document.Status = DocumentStatus.Failed;
            document.Error = ex.Message;
            document.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return false;
        }
    }
}
