using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;

namespace Document_Rag.Api.Endpoints;

public static class HealthEndpoints
{
    // Ollama's /api/tags returns {"models":[{"name":"..."}]}
    private record OllamaTags(List<OllamaModel> Models);
    private record OllamaModel(string Name);

    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", async (
            AppDbContext db,
            IHttpClientFactory httpFactory,
            IOptions<OllamaOptions> opts) =>
        {
            var dbOk = await db.Database.CanConnectAsync();

            var http = httpFactory.CreateClient();
            var tags = await http.GetFromJsonAsync<OllamaTags>($"{opts.Value.BaseUrl}/api/tags");
            var modelNames = tags?.Models.Select(m => m.Name).ToList() ?? [];
            var embeddingOk = modelNames.Any(n => n.Contains(opts.Value.EmbeddingModel));
            var chatOk = modelNames.Any(n => n.Contains(opts.Value.ChatModel));

            return Results.Ok(new
            {
                database = dbOk ? "ok" : "error",
                embeddingModel = embeddingOk ? "ok" : $"not found ({opts.Value.EmbeddingModel})",
                chatModel = chatOk ? "ok" : $"not found ({opts.Value.ChatModel})"
            });
        });
    }
}
