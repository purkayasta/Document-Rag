using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;
using Document_Rag.Services.Services;

namespace Document_Rag.Services.BackgroundServices;

public sealed class DocumentProcessingWorker(
    IServiceScopeFactory scopeFactory,
    IDocumentQueue queue,
    IngestionMetrics metrics,
    ILogger<DocumentProcessingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverPendingDocumentsAsync(stoppingToken);
        logger.LogInformation("Document processing worker started");

        await foreach (var documentId in queue.DequeueAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var ingestion = scope.ServiceProvider.GetRequiredService<DocumentIngestionService>();
                var ok = await ingestion.ProcessAsync(documentId, stoppingToken);

                if (ok)
                    metrics.RecordSuccess();
                else
                    metrics.RecordFailure();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to process document {DocumentId}", documentId);
                metrics.RecordFailure();
            }
        }
    }

    private async Task RecoverPendingDocumentsAsync(CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var ids = await db.Documents
            .Where(d => d.Status == DocumentStatus.Pending || d.Status == DocumentStatus.Processing)
            .Select(d => d.Id)
            .ToListAsync(stoppingToken);

        foreach (var id in ids)
            queue.Enqueue(id);

        if (ids.Count > 0)
            logger.LogInformation("Re-enqueued {Count} unfinished document(s) on startup", ids.Count);
    }
}
