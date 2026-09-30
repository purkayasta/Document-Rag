using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public sealed record HealthReport(
    bool DatabaseOk,
    string DatabaseName,
    bool EmbeddingModelOk,
    bool ChatModelOk,
    string EmbeddingModel,
    string ChatModel);

public interface IHealthService
{
    /// <summary>Checks connectivity to the database and Ollama's embedding and chat models.</summary>
    Task<HealthReport> CheckAsync();
}

public sealed class HealthService(AppDbContext db, IHttpClientFactory httpFactory, IOptions<OllamaOptions> opts, ILogger<HealthService> logger) : IHealthService
{
    private record OllamaTags(List<OllamaModel> Models);
    private record OllamaModel(string Name);

    public async Task<HealthReport> CheckAsync()
    {
        var dbOk = await db.Database.CanConnectAsync();
        var dbName = db.Database.GetDbConnection().Database;

        var http = httpFactory.CreateClient();
        var tags = await http.GetFromJsonAsync<OllamaTags>($"{opts.Value.BaseUrl}/api/tags");
        var modelNames = tags?.Models.Select(m => m.Name).ToList() ?? [];
        var embeddingOk = modelNames.Any(n => n.Contains(opts.Value.EmbeddingModel));
        var chatOk = modelNames.Any(n => n.Contains(opts.Value.ChatModel));

        if (!dbOk || !embeddingOk || !chatOk)
            logger.LogWarning("Health check degraded: database {DatabaseOk}, embedding model {EmbeddingModelOk}, chat model {ChatModelOk}",
                dbOk, embeddingOk, chatOk);

        return new HealthReport(dbOk, dbName, embeddingOk, chatOk, opts.Value.EmbeddingModel, opts.Value.ChatModel);
    }
}
