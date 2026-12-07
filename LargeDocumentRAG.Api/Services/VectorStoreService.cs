using LargeDocumentRAG.Api.Data;
using LargeDocumentRAG.Api.Models;
using LargeDocumentRAG.Models;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace LargeDocumentRAG.Api.Services;

public sealed class VectorStoreService(RagDbContext db, ILogger<VectorStoreService> logger)
{
    public async Task<List<VectorRecord>> LoadAsync(Guid tenantId)
    {
        return await db.DocumentChunks.AsNoTracking().Where(item => item.TenantId == tenantId && item.Document.TenantId == tenantId).Include(item => item.Document).Select(item => new VectorRecord
        {
            DocumentId = item.DocumentId.ToString("D"),
            DocumentName = item.Document.OriginalFileName,
            ChunkId = item.ChunkNumber,
            PageNumber = item.PageNumber,
            TotalChunks = item.Document.ChunkCount,
            Content = item.Text,
            Embedding = item.Embedding.ToArray()
        }).ToListAsync();
    }



    public async Task<List<SearchResult>> SearchAsync(
        float[] embedding,
        Guid tenantId,
        int topK,
        CancellationToken cancellationToken)
    {
        if (embedding == null || embedding.Length != 1024)
            throw new ArgumentException("Invalid query embedding dimensions.");

        if (topK <= 0)
            throw new ArgumentOutOfRangeException(nameof(topK));

        Vector query = new(embedding);

        var rows = await db.DocumentChunks
            .AsNoTracking()
            .Where(item =>
                item.TenantId == tenantId &&
                item.Document.TenantId == tenantId)
            .OrderBy(item => item.Embedding.CosineDistance(query))
            .Select(item => new
            {
                Item = item,
                DocumentName = item.Document.OriginalFileName,
                TotalChunks = item.Document.ChunkCount,
                Distance = item.Embedding.CosineDistance(query)
            })
            .Take(topK)
            .ToListAsync(cancellationToken);

        return rows.Select(row => new SearchResult
        {
            Record = new VectorRecord
            {
                DocumentId = row.Item.DocumentId.ToString("D"),
                DocumentName = row.DocumentName,
                ChunkId = row.Item.ChunkNumber,
                PageNumber = row.Item.PageNumber,
                TotalChunks = row.TotalChunks,
                Content = row.Item.Text,
                Embedding = row.Item.Embedding.ToArray()
            },
            SimilarityScore = 1d - row.Distance
        }).ToList();
    }


    public async Task ReplaceDocumentAsync(Guid documentId, Guid tenantId, IEnumerable<VectorRecord> records, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.DocumentChunks.Where(item => item.DocumentId == documentId && item.TenantId == tenantId).ExecuteDeleteAsync(cancellationToken);
        foreach (VectorRecord record in records)
            db.DocumentChunks.Add(new DocumentChunkEntity
            {
                Id = Guid.NewGuid(), TenantId = tenantId, DocumentId = documentId, ChunkNumber = record.ChunkId,
                PageNumber = record.PageNumber, Text = record.Content, Embedding = new Vector(record.Embedding)
            });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Persisted vectors for document {DocumentId}", documentId);
    }

    public Task<int> CountAsync(Guid tenantId, CancellationToken cancellationToken) => db.DocumentChunks.CountAsync(item => item.TenantId == tenantId, cancellationToken);
    public string GetVersion() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
}
