using Document_Rag.Api.Logging;
using Document_Rag.Services.Health;

namespace Document_Rag.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", async (IHealthService health, CancellationToken cancellationToken) =>
        {
            var report = await health.CheckAsync(cancellationToken);
            return Results.Ok(new
            {
                database = new { ok = report.DatabaseOk, name = report.DatabaseName },
                embeddingModel = new { ok = report.EmbeddingModelOk, name = report.EmbeddingModel },
                chatModel = new { ok = report.ChatModelOk, name = report.ChatModel },
                enrichmentModel = new { ok = report.EnrichmentModelOk, name = report.EnrichmentModel }
            });
        }).AsSystemEndpoint();
    }
}
