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
    bool EnrichmentModelOk,
    string EmbeddingModel,
    string ChatModel,
    string EnrichmentModel);

public interface IHealthService
{
    /// <summary>Checks connectivity to the database and the availability of the embedding, chat and enrichment models.</summary>
    Task<HealthReport> CheckAsync();
}

public sealed class HealthService(AppDbContext db, IAiProvider aiProvider, IOptions<AiOptions> opts, ILogger<HealthService> logger) : IHealthService
{
    public async Task<HealthReport> CheckAsync()
    {
        var ai = opts.Value;
        var dbOk = await db.Database.CanConnectAsync();
        var dbName = db.Database.GetDbConnection().Database;

        var modelNames = await aiProvider.GetAvailableModelNamesAsync();
        var embeddingOk = modelNames.Any(n => n.Contains(ai.EmbeddingModel));
        var chatOk = modelNames.Any(n => n.Contains(ai.ChatModel));
        var enrichmentOk = modelNames.Any(n => n.Contains(ai.EffectiveEnrichmentModel));

        if (!dbOk || !embeddingOk || !chatOk || !enrichmentOk)
            logger.LogWarning("Health check degraded: database {DatabaseOk}, embedding model {EmbeddingModelOk}, chat model {ChatModelOk}, enrichment model {EnrichmentModelOk}",
                dbOk, embeddingOk, chatOk, enrichmentOk);

        return new HealthReport(dbOk, dbName, embeddingOk, chatOk, enrichmentOk, ai.EmbeddingModel, ai.ChatModel, ai.EffectiveEnrichmentModel);
    }
}
