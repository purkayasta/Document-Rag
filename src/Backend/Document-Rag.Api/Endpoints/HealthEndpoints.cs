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
                database = report.DatabaseOk ? "ok" : "error",
                embeddingModel = report.EmbeddingModelOk ? "ok" : $"not found ({report.EmbeddingModel})",
                chatModel = report.ChatModelOk ? "ok" : $"not found ({report.ChatModel})"
            });
        });
    }
}
