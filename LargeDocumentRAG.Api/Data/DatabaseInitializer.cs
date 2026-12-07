using System.Text.Json;
using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.Models;
using LargeDocumentRAG.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;

namespace LargeDocumentRAG.Api.Data;

public sealed class DatabaseInitializer(
    RagDbContext db,
    IWebHostEnvironment environment,
    IOptions<RagOptions> ragOptions,
    IOptions<DocumentOptions> documentOptions,
    IOptions<DatabaseOptions> databaseOptions,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlRawAsync(
    "CREATE EXTENSION IF NOT EXISTS vector",
    cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
        await AssignLegacyRowsToConfiguredTenantAsync(cancellationToken);
        if (databaseOptions.Value.AutoMigrateJson)
            await MigrateJsonAsync(cancellationToken);
    }

    private async Task AssignLegacyRowsToConfiguredTenantAsync(CancellationToken cancellationToken)
    {
        int legacyRowCount =
            await db.KnowledgeBases.CountAsync(item => item.TenantId == Guid.Empty, cancellationToken) +
            await db.Documents.CountAsync(item => item.TenantId == Guid.Empty, cancellationToken) +
            await db.DocumentChunks.CountAsync(item => item.TenantId == Guid.Empty, cancellationToken) +
            await db.IndexingJobs.CountAsync(item => item.TenantId == Guid.Empty, cancellationToken);
        if (legacyRowCount == 0)
            return;

        Guid? configuredTenantId = databaseOptions.Value.LegacyTenantId;
        if (configuredTenantId is null || configuredTenantId == Guid.Empty)
            throw new InvalidOperationException(
                "Existing tenant-isolated rows still use Guid.Empty. Configure Database:LegacyTenantId with the approved tenant GUID before starting the API.");

        bool knowledgeBaseConflict = await db.KnowledgeBases.AnyAsync(
            legacy => legacy.TenantId == Guid.Empty &&
                db.KnowledgeBases.Any(existing =>
                    existing.TenantId == configuredTenantId && existing.Name == legacy.Name),
            cancellationToken);
        if (knowledgeBaseConflict)
            throw new InvalidOperationException(
                "Legacy and configured tenant rows contain duplicate knowledge-base names. Resolve that tenant mapping explicitly before starting the API.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.KnowledgeBases
            .Where(item => item.TenantId == Guid.Empty)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TenantId, configuredTenantId.Value), cancellationToken);
        await db.Documents
            .Where(item => item.TenantId == Guid.Empty)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TenantId, configuredTenantId.Value), cancellationToken);
        await db.DocumentChunks
            .Where(item => item.TenantId == Guid.Empty)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TenantId, configuredTenantId.Value), cancellationToken);
        await db.IndexingJobs
            .Where(item => item.TenantId == Guid.Empty)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.TenantId, configuredTenantId.Value), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Assigned {LegacyRowCount} legacy rows to the configured tenant.", legacyRowCount);
    }

    private async Task MigrateJsonAsync(CancellationToken cancellationToken)
    {
        Guid tenantId = databaseOptions.Value.LegacyTenantId
            ?? throw new InvalidOperationException("Database:LegacyTenantId must be configured when Database:AutoMigrateJson is enabled.");
        string root = environment.ContentRootPath;
        string vectorsPath = Resolve(root, ragOptions.Value.VectorsPath);
        string metadataPath = Resolve(root, documentOptions.Value.MetadataPath);
        string backupDirectory = Path.Combine(Path.GetDirectoryName(vectorsPath) ?? root, "json-backups");
        Directory.CreateDirectory(backupDirectory);
        KnowledgeBaseEntity knowledgeBase = await db.KnowledgeBases.FirstOrDefaultAsync(item => item.Name == "Default" && item.TenantId == tenantId, cancellationToken)
            ?? new KnowledgeBaseEntity { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Default", CreatedAt = DateTimeOffset.UtcNow };
        if (knowledgeBase.Id != default && db.Entry(knowledgeBase).State == EntityState.Detached)
            db.KnowledgeBases.Add(knowledgeBase);

        if (File.Exists(vectorsPath))
        {
            string backup = Path.Combine(backupDirectory, $"vectors-{File.GetLastWriteTimeUtc(vectorsPath):yyyyMMddHHmmss}.json");
            if (!File.Exists(backup)) File.Copy(vectorsPath, backup);
            List<VectorRecord> records = JsonSerializer.Deserialize<List<VectorRecord>>(await File.ReadAllTextAsync(vectorsPath, cancellationToken)) ?? [];
            foreach (IGrouping<Guid, VectorRecord> group in records.Where(item => Guid.TryParse(item.DocumentId, out _)).GroupBy(item => Guid.Parse(item.DocumentId!)))
            {
                if (await db.Documents.AnyAsync(item => item.Id == group.Key, cancellationToken)) continue;
                VectorRecord first = group.First();
                DocumentEntity document = new()
                {
                    Id = group.Key, TenantId = tenantId, KnowledgeBase = knowledgeBase, OriginalFileName = first.DocumentName, StoredFileName = first.DocumentName,
                    StoragePath = documentOptions.Value.StoragePath, FileSize = 0, UploadedAt = DateTimeOffset.UtcNow,
                    PageCount = group.Max(item => item.PageNumber), ChunkCount = group.Count(), Status = DocumentStatus.Indexed
                };
                document.Chunks = group.Select(item => new DocumentChunkEntity { Id = Guid.NewGuid(), TenantId = tenantId, ChunkNumber = item.ChunkId, PageNumber = item.PageNumber, Text = item.Content, Embedding = new Vector(item.Embedding) }).ToList();
                db.Documents.Add(document);
            }
        }
        if (File.Exists(metadataPath))
        {
            string backup = Path.Combine(backupDirectory, $"metadata-{File.GetLastWriteTimeUtc(metadataPath):yyyyMMddHHmmss}.json");
            if (!File.Exists(backup)) File.Copy(metadataPath, backup);
            List<DocumentMetadata>? metadata = JsonSerializer.Deserialize<List<DocumentMetadata>>(await File.ReadAllTextAsync(metadataPath, cancellationToken));
            foreach (DocumentMetadata item in metadata ?? [])
            {
                DocumentEntity? document = await db.Documents.FindAsync([item.Id], cancellationToken);
                if (document is null)
                {
                    db.Documents.Add(new DocumentEntity { Id = item.Id, TenantId = tenantId, KnowledgeBase = knowledgeBase, OriginalFileName = item.OriginalFileName, StoredFileName = item.StoredFileName, StoragePath = documentOptions.Value.StoragePath, FileSize = item.FileSize, UploadedAt = item.UploadedAt, PageCount = item.PageCount, ChunkCount = item.ChunkCount, Status = item.Status, Error = item.Error });
                }
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("PostgreSQL JSON migration completed. Documents={Documents} Chunks={Chunks}", await db.Documents.CountAsync(cancellationToken), await db.DocumentChunks.CountAsync(cancellationToken));
    }

    private static string Resolve(string root, string path) => Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(root, path));
}
