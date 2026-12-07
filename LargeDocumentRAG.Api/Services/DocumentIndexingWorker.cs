using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.Data;
using LargeDocumentRAG.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LargeDocumentRAG.Api.Services;

public sealed class DocumentIndexingWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<DatabaseOptions> databaseOptions,
    ILogger<DocumentIndexingWorker> logger) : BackgroundService
{
    private readonly DatabaseOptions _options = databaseOptions.Value;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, Math.Max(1, _options.IndexingWorkerCount)).Select(_ => RunWorkerAsync(stoppingToken)));

    private async Task RunWorkerAsync(CancellationToken stoppingToken)
    {
        await RecoverInterruptedJobsAsync(stoppingToken);
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(Math.Max(1, _options.IndexingPollSeconds)));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNextAsync(stoppingToken);
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                logger.LogError(exception, "Document indexing worker failed while polling the job queue.");
                try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); } catch (OperationCanceledException) { }
            }
        }
    }

    private async Task RecoverInterruptedJobsAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        RagDbContext db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        int recovered = await db.IndexingJobs.Where(item => item.Status == DocumentStatus.Processing)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Status, DocumentStatus.Pending)
                .SetProperty(item => item.NextAttemptAt, DateTimeOffset.UtcNow)
                .SetProperty(item => item.Error, "Recovered after application restart."), cancellationToken);
        if (recovered > 0) logger.LogInformation("Recovered {Count} interrupted indexing jobs after restart", recovered);
    }

    private async Task ProcessNextAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        RagDbContext db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        IndexingJobEntity? job = await ClaimNextJobAsync(db, cancellationToken);
        if (job is null) return;

        DocumentManagementService documents = scope.ServiceProvider.GetRequiredService<DocumentManagementService>();
        try
        {
            await documents.ProcessJobAsync(job.Id, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unhandled indexing failure. JobId={JobId} DocumentId={DocumentId}", job.Id, job.DocumentId);
            await MarkFailureAsync(job.Id, exception, cancellationToken);
        }
    }

    private async Task<IndexingJobEntity?> ClaimNextJobAsync(RagDbContext db, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        IndexingJobEntity? job = await db.IndexingJobs
            .FromSqlRaw("SELECT * FROM \"indexing_jobs\" WHERE \"Status\" = 'Pending' AND (\"NextAttemptAt\" IS NULL OR \"NextAttemptAt\" <= now()) ORDER BY \"CreatedAt\" FOR UPDATE SKIP LOCKED LIMIT 1")
            .FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        job.Status = DocumentStatus.Processing;
        job.StartedAt = DateTimeOffset.UtcNow;
        job.AttemptCount++;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Claimed indexing job. JobId={JobId} DocumentId={DocumentId} Attempt={Attempt}", job.Id, job.DocumentId, job.AttemptCount);
        return job;
    }

    private async Task MarkFailureAsync(Guid jobId, Exception exception, CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        RagDbContext db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        IndexingJobEntity? job = await db.IndexingJobs.FirstOrDefaultAsync(item => item.Id == jobId, cancellationToken);
        if (job is null) return;
        job.Error = exception.Message;
        if (job.AttemptCount < Math.Max(1, _options.IndexingMaxAttempts))
        {
            job.Status = DocumentStatus.Pending;
            job.NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, _options.IndexingRetryDelaySeconds) * job.AttemptCount);
        }
        else
        {
            job.Status = DocumentStatus.Failed;
            job.CompletedAt = DateTimeOffset.UtcNow;
        }
        DocumentEntity? document = await db.Documents.FirstOrDefaultAsync(item => item.Id == job.DocumentId, cancellationToken);
        if (document is not null) {
            document.Status = job.Status == DocumentStatus.Failed ? DocumentStatus.Failed : DocumentStatus.Pending;
            document.Error = job.Error;
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
