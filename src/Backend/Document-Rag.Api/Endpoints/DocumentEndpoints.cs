using Microsoft.EntityFrameworkCore;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Services;
using Document_Rag.Services.Services.Exceptions;

namespace Document_Rag.Api.Endpoints;

public static class DocumentEndpoints
{
    private static readonly string[] AllowedExtensions = [".pdf", ".docx", ".txt", ".md"];

    public static void MapDocumentEndpoints(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Document_Rag.Api.Documents");

        app.MapPost("/documents", async (
            IFormFile file,
            DocumentIngestionService ingestion) =>
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext))
                return Results.BadRequest($"Unsupported file type '{ext}'. Allowed: {string.Join(", ", AllowedExtensions)}");

            if (file.Length > 15 * 1024 * 1024)
                return Results.BadRequest("File exceeds 15 MB limit.");

            try
            {
                await using var stream = file.OpenReadStream();
                var doc = await ingestion.IngestAsync(stream, file.FileName);
                return Results.Created($"/documents/{doc.Id}", new
                {
                    doc.Id,
                    doc.FileName,
                    ChunkCount = doc.Chunks.Count,
                    doc.CreatedAt
                });
            }
            catch (DuplicateDocumentException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
            catch (DocumentConversionException ex)
            {
                return Results.UnprocessableEntity(new { error = ex.Message });
            }
            catch (HttpRequestException) // Ollama unreachable during embedding/tagging
            {
                return Results.Problem("AI service (Ollama) is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).DisableAntiforgery();

        app.MapGet("/documents", async (AppDbContext db) =>
        {
            var docs = await db.Documents
                .Select(d => new
                {
                    d.Id,
                    d.FileName,
                    ChunkCount = d.Chunks.Count(),
                    d.Tags,
                    d.CreatedAt
                })
                .OrderByDescending(d => d.CreatedAt)
                .ToListAsync();

            return Results.Ok(docs);
        });

        app.MapDelete("/documents/{id:long}", async (
            long id,
            AppDbContext db,
            IFileStorageService fileStorage) =>
        {
            var doc = await db.Documents.FindAsync(id);
            if (doc is null) return Results.NotFound();

            fileStorage.Delete(doc.StoredPath);
            db.Documents.Remove(doc);           // cascade deletes all DocumentChunks via FK
            await db.SaveChangesAsync();

            logger.LogInformation("Deleted document {DocumentId} ({FileName})", id, doc.FileName);
            return Results.NoContent();
        });
    }
}
