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

    private const string NoTextError =
        "No text could be extracted. If this is a scanned PDF, its pages are images, and OCR isn't supported yet.";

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

        // The same name with different content is a new version; ProcessAsync removes the older one once this one is searchable.
        if (await db.Documents.AnyAsync(d => d.ContentHash == hash, cancellationToken))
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

        List<Document> superseded = [];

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

            // Nothing to search: fail it visibly instead of a Completed document no question can ever find,
            // and skip the enrichment and embedding calls. An older version with text stays in place.
            if (chunks.Count == 0)
            {
                logger.LogWarning("No text extracted from document {DocumentId} ({FileName}); marking it failed",
                    documentId, document.FileName);
                await MarkDocumentFailedAsync(documentId, NoTextError);
                return false;
            }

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

            superseded = await GetOlderVersionsAsync(document, cancellationToken);

            // One save, so the old versions disappear exactly when the new chunks appear.
            db.Documents.RemoveRange(superseded);
            db.DocumentChunks.AddRange(allChunks);
            document.Status = DocumentStatus.Completed;
            document.ProcessedAt = DateTime.UtcNow;
            document.Error = null;
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Completed document {DocumentId} ({FileName}): {ChunkCount} chunks in {ElapsedMs:0} ms",
                documentId, document.FileName, allChunks.Count, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        }
        // A shutdown cancellation is not a failure: the document stays Processing, so startup recovery picks it up again.
        // Any other exception is a real failure, even if shutdown has started.
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Processing failed for document {DocumentId} ({FileName})", documentId, document.FileName);
            await MarkDocumentFailedAsync(documentId, ex.Message);
            return false;
        }

        // Outside the try: the new version is already saved, so a file that cannot be deleted must not mark it Failed.
        DeleteSupersededFiles(superseded);
        return true;
    }

    private Task<List<Document>> GetOlderVersionsAsync(Document document, CancellationToken cancellationToken) =>
        db.Documents
            .Where(d => d.FileName == document.FileName && d.Id < document.Id)
            .ToListAsync(cancellationToken);

    private void DeleteSupersededFiles(List<Document> superseded)
    {
        foreach (var old in superseded)
        {
            logger.LogInformation("Replaced document {DocumentId} ({FileName}) with a newer upload", old.Id, old.FileName);

            try
            {
                fileStorage.Delete(old.StoredPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The new version is already committed; a stuck old file must not fail the ingestion.
                logger.LogWarning(ex, "Could not delete superseded file for document {DocumentId} ({StoredPath})", old.Id, old.StoredPath);
            }
        }
    }

    // Updates the row directly: SaveChanges would resend the pending changes that may be what failed.
    // Not cancellable, so a failure is still recorded while the app is stopping.
    private Task MarkDocumentFailedAsync(long documentId, string error)
    {
        var now = DateTime.UtcNow;
        return db.Documents
            .Where(d => d.Id == documentId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Status, DocumentStatus.Failed)
                .SetProperty(d => d.Error, error)
                .SetProperty(d => d.ProcessedAt, now)
                .SetProperty(d => d.UpdatedAt, now));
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
