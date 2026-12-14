using Document_Rag.Services.Services;

namespace Document_Rag.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", async (IHealthService health) =>
        {
            var report = await health.CheckAsync();
            return Results.Ok(new
            {
                database = new { ok = report.DatabaseOk, name = report.DatabaseName },
                embeddingModel = new { ok = report.EmbeddingModelOk, name = report.EmbeddingModel },
                chatModel = new { ok = report.ChatModelOk, name = report.ChatModel },
                enrichmentModel = new { ok = report.EnrichmentModelOk, name = report.EnrichmentModel }
            });
        });
    }
}
