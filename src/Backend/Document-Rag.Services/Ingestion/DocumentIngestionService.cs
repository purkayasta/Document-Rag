using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Npgsql;
using Pgvector;
using Document_Rag.Services.Documents;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Infrastructure.Entities;
using Document_Rag.Services.Ingestion.Chunking;
using Document_Rag.Services.Ingestion.Enrichment;
using Document_Rag.Services.Models.Documents;

namespace Document_Rag.Services.Ingestion;

public sealed class DocumentIngestionService(
    AppDbContext db,
    DocumentConverterService converterService,
    IChunkingService chunkingService,
    IDocumentEnricher enricher,
    ChunkEmbeddingTextBuilder embeddingTextBuilder,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IFileStorageService fileStorage,
    ILogger<DocumentIngestionService> logger)
{
    private const int EmbeddingBatchSize = 5;

    // The worker processes one document at a time with no user to cancel it, so a hung embedding call must not block the queue.
    // Generous enough for the first call, which may wait for the model to load.
    private static readonly TimeSpan EmbeddingBatchTimeout = TimeSpan.FromMinutes(2);

    public async Task<Document> AcceptAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        logger.LogInformation("Accepting {FileName} ({Bytes} bytes)", fileName, bytes.Length);

        var hash = FileHasher.ComputeSha256(new MemoryStream(bytes));

        var existing = await db.Documents
            .Where(d => d.ContentHash == hash || d.FileName == fileName)
            .Select(d => new ExistingDocument(d.Id, d.FileName, d.ContentHash))
            .ToListAsync(cancellationToken);

        var decision = DocumentUploadPolicy.Decide(hash, fileName, existing);
        if (decision.Action == UploadAction.Duplicate)
            throw new DuplicateDocumentException("This document is already indexed.");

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

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            fileStorage.Delete(storedPath);
            throw new DuplicateDocumentException("This document is already indexed.");
        }
        catch
        {
            fileStorage.Delete(storedPath);
            throw;
        }

        if (decision.Action == UploadAction.Replace)
            await DeleteReplacedDocumentsAsync(decision.ReplacedIds, fileName, cancellationToken);

        logger.LogInformation("Accepted {FileName} as document {DocumentId}; queued for processing", fileName, document.Id);
        return document;
    }

    // Runs only after the new document is saved, so a failed upload never loses the old one.
    private async Task DeleteReplacedDocumentsAsync(IReadOnlyList<long> ids, string fileName, CancellationToken cancellationToken)
    {
        var replaced = await db.Documents.Where(d => ids.Contains(d.Id)).ToListAsync(cancellationToken);
        logger.LogInformation("Replacing {Count} existing document(s) named {FileName} with the new upload", replaced.Count, fileName);

        db.Documents.RemoveRange(replaced);
        await db.SaveChangesAsync(cancellationToken);
        foreach (var old in replaced) fileStorage.Delete(old.StoredPath);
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
            logger.LogInformation("Converted {FileName} to {CharCount} chars of markdown in {ChunkCount} chunks",
                document.FileName, markdown.Length, chunks.Count);

            var enrichment = await enricher.EnrichAsync(document.FileName, markdown, cancellationToken);
            document.Summary = enrichment.Summary;
            document.Facts = enrichment.Facts.Count > 0 ? string.Join('\n', enrichment.Facts) : null;

            var allChunks = new List<DocumentChunk>();
            foreach (var batch in chunks.Chunk(EmbeddingBatchSize))
            {
                var texts = batch.Select(c => embeddingTextBuilder.Build(document.FileName, document.Summary, c)).ToList();
                var embeddings = await EmbedBatchAsync(texts, cancellationToken);
                for (var i = 0; i < batch.Length; i++)
                {
                    allChunks.Add(new DocumentChunk
                    {
                        DocumentId = document.Id,
                        ChunkIndex = allChunks.Count,
                        HeadingPath = batch[i].HeadingPath,
                        Content = batch[i].Text,
                        Embedding = new Vector(embeddings[i].Vector.ToArray())
                    });
                }
            }

            db.DocumentChunks.AddRange(allChunks);
            document.Status = DocumentStatus.Completed;
            document.ProcessedAt = DateTime.UtcNow;
            document.Error = null;
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Completed document {DocumentId} ({FileName}): {ChunkCount} chunks in {ElapsedMs:0} ms",
                documentId, document.FileName, allChunks.Count, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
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

    private async Task<GeneratedEmbeddings<Embedding<float>>> EmbedBatchAsync(List<string> texts, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(EmbeddingBatchTimeout);

        try
        {
            return await embeddingGenerator.GenerateAsync(texts, cancellationToken: timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Embedding a batch of {texts.Count} chunks did not finish within {EmbeddingBatchTimeout.TotalSeconds:0} s.");
        }
    }
}
