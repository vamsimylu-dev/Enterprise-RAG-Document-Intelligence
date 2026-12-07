using LargeDocumentRAG.Api.Data;
using LargeDocumentRAG.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LargeDocumentRAG.Api.Services;

public sealed class IndexingRecoveryService(IServiceScopeFactory scopeFactory, ILogger<IndexingRecoveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        using IServiceScope scope = scopeFactory.CreateScope();
        RagDbContext db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        DocumentManagementService documents = scope.ServiceProvider.GetRequiredService<DocumentManagementService>();
        List<Guid> ids = await db.IndexingJobs.Where(job => job.Status == DocumentStatus.Pending || job.Status == DocumentStatus.Processing).Select(job => job.DocumentId).Distinct().ToListAsync(stoppingToken);
        foreach (Guid id in ids)
        {
            try { await documents.ReindexAsync(id, stoppingToken); }
            catch (Exception exception) { logger.LogError(exception, "Unable to recover indexing job for {DocumentId}", id); }
        }
        if (ids.Count > 0) logger.LogInformation("Recovered {Count} unfinished indexing jobs", ids.Count);
    }
}
