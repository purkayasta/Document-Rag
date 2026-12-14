using Microsoft.EntityFrameworkCore;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Services;

public sealed record DocumentSearchResult(long DocumentId, string FileName, string? Summary, string? Facts);

public interface IKeywordSearchService
{
    /// <summary>Finds up to <paramref name="limit"/> chunks whose heading path or text match the query's words, best match first.</summary>
    Task<IReadOnlyList<ChunkSearchResult>> SearchChunksAsync(string query, int limit, CancellationToken cancellationToken = default);

    /// <summary>Finds up to <paramref name="limit"/> completed documents whose file name, summary or facts match the query's words, best match first.</summary>
    Task<IReadOnlyList<DocumentSearchResult>> SearchDocumentsAsync(string query, int limit, CancellationToken cancellationToken = default);
}

// The expressions below must stay identical to FullTextSearch.ChunkSearchSql / DocumentSearchSql so the GIN indexes apply.
public sealed class KeywordSearchService(AppDbContext db) : IKeywordSearchService
{
    public async Task<IReadOnlyList<ChunkSearchResult>> SearchChunksAsync(string query, int limit, CancellationToken cancellationToken = default)
    {
        var rows = await db.DocumentChunks
            .Where(c => EF.Functions.ToTsVector(FullTextSearch.Config, (c.HeadingPath ?? "") + " " + c.Content)
                .Matches(EF.Functions.WebSearchToTsQuery(FullTextSearch.Config, query)))
            .OrderByDescending(c => EF.Functions.ToTsVector(FullTextSearch.Config, (c.HeadingPath ?? "") + " " + c.Content)
                .Rank(EF.Functions.WebSearchToTsQuery(FullTextSearch.Config, query)))
            .Take(limit)
            .Select(c => new { c.Id, c.DocumentId, c.Document.FileName, c.HeadingPath, c.Content })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(r => new ChunkSearchResult(r.Id, r.DocumentId, r.FileName, r.HeadingPath, r.Content, Distance: null, KeywordHit: true))];
    }

    public async Task<IReadOnlyList<DocumentSearchResult>> SearchDocumentsAsync(string query, int limit, CancellationToken cancellationToken = default)
    {
        var rows = await db.Documents
            .Where(d => d.Status == DocumentStatus.Completed
                && EF.Functions.ToTsVector(FullTextSearch.Config, d.FileName + " " + (d.Summary ?? "") + " " + (d.Facts ?? ""))
                    .Matches(EF.Functions.WebSearchToTsQuery(FullTextSearch.Config, query)))
            .OrderByDescending(d => EF.Functions.ToTsVector(FullTextSearch.Config, d.FileName + " " + (d.Summary ?? "") + " " + (d.Facts ?? ""))
                .Rank(EF.Functions.WebSearchToTsQuery(FullTextSearch.Config, query)))
            .Take(limit)
            .Select(d => new DocumentSearchResult(d.Id, d.FileName, d.Summary, d.Facts))
            .ToListAsync(cancellationToken);

        return rows;
    }
}
