using Document_Rag.Services.Services;

namespace Document_Rag.Api.Endpoints;

public static class DocumentEndpoints
{
    private static readonly string[] AllowedExtensions = [".pdf", ".docx", ".txt", ".md"];

    public static void MapDocumentEndpoints(this WebApplication app)
    {
        app.MapPost("/documents", async (IFormFile file, DocumentIngestionService ingestion, IDocumentQueue queue) =>
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext))
                return Results.BadRequest($"Unsupported file type '{ext}'. Allowed: {string.Join(", ", AllowedExtensions)}");

            if (file.Length > 15 * 1024 * 1024)
                return Results.BadRequest("File exceeds 15 MB limit.");

            await using var stream = file.OpenReadStream();
            var doc = await ingestion.AcceptAsync(stream, file.FileName);
            queue.Enqueue(doc.Id);

            return Results.Created($"/documents/{doc.Id}", new
            {
                doc.Id,
                doc.FileName,
                status = doc.Status.ToString()
            });
        }).DisableAntiforgery();

        app.MapGet("/documents", async (IDocumentService documents) =>
            Results.Ok(await documents.GetDocumentsAsync()));

        app.MapGet("/documents/{id:long}", async (long id, IDocumentService documents) =>
        {
            var doc = await documents.GetDocumentAsync(id);
            return doc is null ? Results.NotFound() : Results.Ok(doc);
        });

        app.MapGet("/documents/stats", (IngestionMetrics metrics) =>
            Results.Ok(metrics.Snapshot()));

        app.MapDelete("/documents/{id:long}", async (long id, IDocumentService documents) =>
            await documents.DeleteDocumentAsync(id) ? Results.NoContent() : Results.NotFound());
    }
}
