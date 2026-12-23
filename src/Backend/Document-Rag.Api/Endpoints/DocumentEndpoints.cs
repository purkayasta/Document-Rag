using Document_Rag.Api.Logging;
using Document_Rag.Services.Documents;
using Document_Rag.Services.Ingestion;

namespace Document_Rag.Api.Endpoints;

public static class DocumentEndpoints
{
    private static readonly string[] AllowedExtensions = [".pdf", ".docx", ".txt", ".md"];

    public static void MapDocumentEndpoints(this WebApplication app)
    {
        app.MapPost("/documents", async (IFormFile file, DocumentIngestionService ingestion, IDocumentQueue queue, CancellationToken cancellationToken) =>
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext))
                return Results.BadRequest($"Unsupported file type '{ext}'. Allowed: {string.Join(", ", AllowedExtensions)}");

            if (file.Length > 15 * 1024 * 1024)
                return Results.BadRequest("File exceeds 15 MB limit.");

            await using var stream = file.OpenReadStream();
            var doc = await ingestion.AcceptAsync(stream, file.FileName, cancellationToken);
            queue.Enqueue(doc.Id);

            return Results.Created($"/documents/{doc.Id}", new
            {
                doc.Id,
                doc.FileName,
                status = doc.Status.ToString()
            });
        }).DisableAntiforgery();

        app.MapGet("/documents", async (int? page, int? pageSize, IDocumentService documents, CancellationToken cancellationToken) =>
            Results.Ok(await documents.GetDocumentsAsync(page ?? 1, pageSize ?? 20, cancellationToken)));

        app.MapGet("/documents/{id:long}", async (long id, IDocumentService documents, CancellationToken cancellationToken) =>
        {
            var doc = await documents.GetDocumentAsync(id, cancellationToken);
            return doc is null ? Results.NotFound() : Results.Ok(doc);
        });

        app.MapGet("/documents/stats", (IngestionMetrics metrics) =>
            Results.Ok(metrics.Snapshot())).AsSystemEndpoint();

        app.MapDelete("/documents/{id:long}", async (long id, IDocumentService documents, CancellationToken cancellationToken) =>
            await documents.DeleteDocumentAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound());

        app.MapPost("/documents/{id:long}/retry", async (long id, IDocumentService documents, IDocumentQueue queue, CancellationToken cancellationToken) =>
        {
            if (!await documents.RetryDocumentAsync(id, cancellationToken)) return Results.NotFound();
            queue.Enqueue(id);
            return Results.NoContent();
        });
    }
}
