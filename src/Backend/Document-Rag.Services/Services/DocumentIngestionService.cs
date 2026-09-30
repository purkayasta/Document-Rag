using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Pgvector;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;
using Document_Rag.Services.Services.Exceptions;
using Document_Rag.Services.Services.Helpers;

namespace Document_Rag.Services.Services;

public sealed class DocumentIngestionService(
    AppDbContext db,
    DocumentConverterService converterService,
    IChunkingService chunkingService,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IFileStorageService fileStorage,
    TagGenerationService tagGenerationService,
    ILogger<DocumentIngestionService> logger)
{
    private const int EmbeddingBatchSize = 5;

    public async Task<Document> AcceptAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        logger.LogInformation("Accepting {FileName} ({Bytes} bytes)", fileName, bytes.Length);

        var hash = FileHasher.ComputeSha256(new MemoryStream(bytes));

        if (await db.Documents.AnyAsync(d => d.ContentHash == hash, cancellationToken))
            throw new DuplicateDocumentException("This document is already indexed.");

        var existing = await db.Documents.FirstOrDefaultAsync(d => d.FileName == fileName, cancellationToken);
        if (existing is not null)
        {
            logger.LogInformation("Replacing existing document {DocumentId} ({FileName}) with the new upload", existing.Id, fileName);
            fileStorage.Delete(existing.StoredPath);
            db.Documents.Remove(existing);
            await db.SaveChangesAsync(cancellationToken);
        }

        var storedPath = await fileStorage.SaveAsync(bytes, fileName, hash, cancellationToken);

        var document = new Document
        {
            FileName = fileName,
            StoredPath = storedPath,
            ContentHash = hash,
            MarkdownContent = string.Empty,
            Status = DocumentStatus.Pending
        };
        db.Documents.Add(document);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Accepted {FileName} as document {DocumentId}; queued for processing", fileName, document.Id);
        return document;
    }

    public async Task<bool> ProcessAsync(long documentId, CancellationToken cancellationToken = default)
    {
        var document = await db.Documents.FindAsync([documentId], cancellationToken);
        if (document is null)
        {
            logger.LogWarning("Processing skipped: document {DocumentId} not found", documentId);
            return false;
        }

        var startedAt = Stopwatch.GetTimestamp();
        logger.LogInformation("Processing document {DocumentId} ({FileName})", documentId, document.FileName);

        document.Status = DocumentStatus.Processing;
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            var staleChunks = await db.DocumentChunks.Where(c => c.DocumentId == document.Id).ToListAsync(cancellationToken);
            if (staleChunks.Count > 0)
            {
                db.DocumentChunks.RemoveRange(staleChunks);
                await db.SaveChangesAsync(cancellationToken);
            }

            var bytes = await fileStorage.ReadAsync(document.StoredPath, cancellationToken);
            var markdown = await converterService.ConvertToMarkdownAsync(new MemoryStream(bytes), document.FileName, cancellationToken);
            document.MarkdownContent = markdown;

            var chunks = await chunkingService.ChunkAsync(markdown, cancellationToken);
            logger.LogInformation("Converted {FileName} to {CharCount} chars of markdown; embedding {ChunkCount} chunks",
                document.FileName, markdown.Length, chunks.Count);

            var allChunks = new List<DocumentChunk>();
            foreach (var batch in chunks.Chunk(EmbeddingBatchSize))
            {
                var embeddings = await embeddingGenerator.GenerateAsync(batch.ToList(), cancellationToken: cancellationToken);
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
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Indexed {FileName}: {ChunkCount} chunks", document.FileName, allChunks.Count);

            try
            {
                var (tags, centroid) = await tagGenerationService.GenerateAsync(markdown, cancellationToken);
                if (tags.Count > 0)
                {
                    document.Tags = tags;
                    document.TagsEmbedding = centroid;
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Tag generation failed for {FileName}; document indexed without tags.", document.FileName);
            }

            document.Status = DocumentStatus.Completed;
            document.ProcessedAt = DateTime.UtcNow;
            document.Error = null;
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Completed document {DocumentId} ({FileName}) in {ElapsedMs:0} ms",
                documentId, document.FileName, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Processing failed for document {DocumentId} ({FileName})", documentId, document.FileName);
            document.Status = DocumentStatus.Failed;
            document.Error = ex.Message;
            document.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);
            return false;
        }
    }
}
