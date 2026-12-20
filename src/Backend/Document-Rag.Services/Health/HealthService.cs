using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Ai;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models.Health;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Health;

public interface IHealthService
{
    /// <summary>
    /// Checks connectivity to the database and the availability of the embedding, chat and enrichment models.
    /// An unreachable or unresponsive model provider is reported as unavailable models, not thrown.
    /// </summary>
    Task<HealthReport> CheckAsync(CancellationToken cancellationToken = default);
}

public sealed class HealthService(AppDbContext db, IAiProvider aiProvider, IOptions<AiOptions> opts, ILogger<HealthService> logger) : IHealthService
{
    public async Task<HealthReport> CheckAsync(CancellationToken cancellationToken = default)
    {
        var ai = opts.Value;
        var dbOk = await db.Database.CanConnectAsync(cancellationToken);
        var dbName = db.Database.GetDbConnection().Database;

        var modelNames = await GetModelNamesOrEmptyAsync(cancellationToken);
        var embeddingOk = modelNames.Any(n => n.Contains(ai.EmbeddingModel));
        var chatOk = modelNames.Any(n => n.Contains(ai.ChatModel));
        var enrichmentOk = modelNames.Any(n => n.Contains(ai.EffectiveEnrichmentModel));

        if (!dbOk || !embeddingOk || !chatOk || !enrichmentOk)
            logger.LogWarning("Health check degraded: database {DatabaseOk}, embedding model {EmbeddingModelOk}, chat model {ChatModelOk}, enrichment model {EnrichmentModelOk}",
                dbOk, embeddingOk, chatOk, enrichmentOk);

        return new HealthReport(dbOk, dbName, embeddingOk, chatOk, enrichmentOk, ai.EmbeddingModel, ai.ChatModel, ai.EffectiveEnrichmentModel);
    }

    private async Task<IReadOnlyList<string>> GetModelNamesOrEmptyAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await aiProvider.GetAvailableModelNamesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not list the AI provider's models; reporting them as unavailable");
            return [];
        }
    }
}
