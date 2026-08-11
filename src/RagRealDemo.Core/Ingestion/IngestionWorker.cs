using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Persistence;

namespace RagRealDemo.Core.Ingestion;

/// <summary>
/// Drains the ingestion queue one document at a time. Sequential on purpose: embedding
/// calls are rate-limited, and ingestion latency matters far less than upload latency,
/// which the queue already decoupled.
/// </summary>
public sealed class IngestionWorker(
    IngestionQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<IngestionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RequeueUnfinishedAsync(stoppingToken);

        await foreach (var request in queue.ReadAllAsync(stoppingToken))
        {
            var documentId = request.DocumentId;

            try
            {
                // Resolved inside the try on purpose: constructing the ingestor can itself
                // fail — a missing API key, for one — and that must fail the document, not
                // the host. An unhandled throw here would stop the BackgroundService and
                // take the whole web application down with it.
                using var scope = scopeFactory.CreateScope();
                var ingestor = scope.ServiceProvider.GetRequiredService<DocumentIngestor>();

                await ingestor.IngestAsync(request, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled failure ingesting document {DocumentId}", documentId);
                await TryRecordFailureAsync(documentId, ex.Message, stoppingToken);
            }
        }
    }

    /// <summary>
    /// Records a failure the ingestor never got the chance to record itself. Best-effort:
    /// if even this fails the document stays Pending and is retried on the next start.
    /// </summary>
    private async Task TryRecordFailureAsync(Guid documentId, string reason, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();

            var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
            if (document is null)
            {
                return;
            }

            document.MarkFailed(reason);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not record the ingestion failure for document {DocumentId}", documentId);
        }
    }

    /// <summary>
    /// The queue lives in memory, so a restart strands anything mid-flight. Documents left
    /// Pending or Processing are re-queued rather than waiting for a user to notice.
    /// </summary>
    private async Task RequeueUnfinishedAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();

        var stranded = await db.Documents
            .Where(d => d.Status == IngestionStatus.Pending || d.Status == IngestionStatus.Processing)
            .Select(d => d.Id)
            .ToListAsync(cancellationToken);

        foreach (var id in stranded)
        {
            // No outcome: whatever the fingerprint decided for this document was lost with
            // the process, and inventing one would put a falsehood at the top of its trace.
            await queue.EnqueueAsync(new IngestionRequest(id, null), cancellationToken);
        }

        if (stranded.Count > 0)
        {
            logger.LogInformation("Re-queued {Count} document(s) left unfinished by a previous run", stranded.Count);
        }
    }
}
