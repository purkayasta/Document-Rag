using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Services;

public sealed record DocumentSummary(
    long Id,
    string FileName,
    int ChunkCount,
    List<string> Tags,
    DateTime CreatedAt,
    string Status,
    string? Error);

public sealed record DocumentDetail(
    long Id,
    string FileName,
    int ChunkCount,
    List<string> Tags,
    DateTime CreatedAt,
    string Status,
    string? Error,
    DateTime? ProcessedAt);

public interface IDocumentService
{
    /// <summary>Retrieves a page of document summaries, most recently created first.</summary>
    Task<PagedResult<DocumentSummary>> GetDocumentsAsync(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);

    /// <summary>Retrieves the full detail for a single document.</summary>
    Task<DocumentDetail?> GetDocumentAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Deletes a document along with its stored file and chunks.</summary>
    Task<bool> DeleteDocumentAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Re-queues a failed document for processing.</summary>
    Task<bool> RetryDocumentAsync(long id, CancellationToken cancellationToken = default);
}

public sealed class DocumentService(AppDbContext db, IFileStorageService fileStorage, ILogger<DocumentService> logger) : IDocumentService
{
    public async Task<PagedResult<DocumentSummary>> GetDocumentsAsync(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        (page, pageSize) = PagedResult<DocumentSummary>.Normalize(page, pageSize);

        var query = db.Documents.OrderByDescending(d => d.CreatedAt);
        var totalCount = await query.CountAsync(cancellationToken);
        var rows = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new { d.Id, d.FileName, ChunkCount = d.Chunks.Count(), d.Tags, d.CreatedAt, d.Status, d.Error })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(r => new DocumentSummary(r.Id, r.FileName, r.ChunkCount, r.Tags, r.CreatedAt, r.Status.ToString(), r.Error))
            .ToList();

        return new PagedResult<DocumentSummary>(items, page, pageSize, totalCount);
    }

    public async Task<DocumentDetail?> GetDocumentAsync(long id, CancellationToken cancellationToken = default)
    {
        var doc = await db.Documents
            .Where(d => d.Id == id)
            .Select(d => new { d.Id, d.FileName, ChunkCount = d.Chunks.Count(), d.Tags, d.CreatedAt, d.Status, d.Error, d.ProcessedAt })
            .FirstOrDefaultAsync(cancellationToken);

        return doc is null
            ? null
            : new DocumentDetail(doc.Id, doc.FileName, doc.ChunkCount, doc.Tags, doc.CreatedAt, doc.Status.ToString(), doc.Error, doc.ProcessedAt);
    }

    public async Task<bool> DeleteDocumentAsync(long id, CancellationToken cancellationToken = default)
    {
        var doc = await db.Documents.FindAsync([id], cancellationToken);
        if (doc is null) return false;

        fileStorage.Delete(doc.StoredPath);
        db.Documents.Remove(doc);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Deleted document {DocumentId} ({FileName})", id, doc.FileName);
        return true;
    }

    public async Task<bool> RetryDocumentAsync(long id, CancellationToken cancellationToken = default)
    {
        var doc = await db.Documents.FindAsync([id], cancellationToken);
        if (doc is null || doc.Status != DocumentStatus.Failed) return false;

        doc.Status = DocumentStatus.Pending;
        doc.Error = null;
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Retrying document {DocumentId} ({FileName})", id, doc.FileName);
        return true;
    }
}
