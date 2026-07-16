using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Services;

public record DocumentSummary(
    long Id,
    string FileName,
    int ChunkCount,
    List<string> Tags,
    DateTime CreatedAt,
    string Status);

public record DocumentDetail(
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
    Task<IReadOnlyList<DocumentSummary>> GetDocumentsAsync();
    Task<DocumentDetail?> GetDocumentAsync(long id);
    Task<bool> DeleteDocumentAsync(long id);
}

public class DocumentService(AppDbContext db, IFileStorageService fileStorage, ILogger<DocumentService> logger) : IDocumentService
{
    public async Task<IReadOnlyList<DocumentSummary>> GetDocumentsAsync()
    {
        var rows = await db.Documents
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new { d.Id, d.FileName, ChunkCount = d.Chunks.Count(), d.Tags, d.CreatedAt, d.Status })
            .ToListAsync();

        return rows
            .Select(r => new DocumentSummary(r.Id, r.FileName, r.ChunkCount, r.Tags, r.CreatedAt, r.Status.ToString()))
            .ToList();
    }

    public async Task<DocumentDetail?> GetDocumentAsync(long id)
    {
        var doc = await db.Documents
            .Where(d => d.Id == id)
            .Select(d => new { d.Id, d.FileName, ChunkCount = d.Chunks.Count(), d.Tags, d.CreatedAt, d.Status, d.Error, d.ProcessedAt })
            .FirstOrDefaultAsync();

        return doc is null
            ? null
            : new DocumentDetail(doc.Id, doc.FileName, doc.ChunkCount, doc.Tags, doc.CreatedAt, doc.Status.ToString(), doc.Error, doc.ProcessedAt);
    }

    public async Task<bool> DeleteDocumentAsync(long id)
    {
        var doc = await db.Documents.FindAsync(id);
        if (doc is null) return false;

        fileStorage.Delete(doc.StoredPath);
        db.Documents.Remove(doc);
        await db.SaveChangesAsync();

        logger.LogInformation("Deleted document {DocumentId} ({FileName})", id, doc.FileName);
        return true;
    }
}
