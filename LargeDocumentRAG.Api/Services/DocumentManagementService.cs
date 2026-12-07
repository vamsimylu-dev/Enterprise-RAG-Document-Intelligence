using System.Collections.Concurrent;
using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.Data;
using LargeDocumentRAG.Api.Models;
using LargeDocumentRAG.Models;
using LargeDocumentRAG.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using LargeDocumentRAG.Api.Security;

namespace LargeDocumentRAG.Api.Services;

public sealed class DocumentManagementService
{
    private readonly PdfReaderService _pdfReader;
    private readonly TextChunkingService _chunking;
    private readonly IEmbeddingProvider _embeddingProvider;
    private readonly VectorStoreService _vectorStore;
    private readonly DocumentOptions _options;
    private readonly ILogger<DocumentManagementService> _logger;
    private readonly string _storagePath;
    private readonly RagDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    public DocumentManagementService(
        PdfReaderService pdfReader,
        TextChunkingService chunking,
        IEmbeddingProvider embeddingProvider,
        VectorStoreService vectorStore,
        RagDbContext db,
        IOptions<DocumentOptions> options,
        IWebHostEnvironment environment,
        ITenantContext tenant,
        ILogger<DocumentManagementService> logger)
    {
        _pdfReader = pdfReader;
        _chunking = chunking;
        _embeddingProvider = embeddingProvider;
        _vectorStore = vectorStore;
        _db = db;
        _tenant = tenant;
        _options = options.Value;
        _logger = logger;
        _storagePath = Resolve(environment.ContentRootPath, options.Value.StoragePath);
        _logger.LogInformation("Document storage configured. ContentRoot={ContentRoot} StoragePath={StoragePath}", environment.ContentRootPath, _storagePath);
    }

    public async Task<IReadOnlyList<DocumentMetadata>> ListAsync(CancellationToken cancellationToken) =>
        await _db.Documents.AsNoTracking().Where(item => item.TenantId == _tenant.TenantId).OrderByDescending(item => item.UploadedAt).Select(ToMetadata).ToListAsync(cancellationToken);

    public async Task<DocumentMetadata?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await _db.Documents.AsNoTracking().Where(item => item.Id == id && item.TenantId == _tenant.TenantId).Select(ToMetadata).FirstOrDefaultAsync(cancellationToken);

    public async Task<DocumentMetadata> CreateAsync(IFormFile file, CancellationToken cancellationToken)
    {
        ValidateUpload(file); Directory.CreateDirectory(_storagePath);
        Guid id = Guid.NewGuid(); string storedFileName = $"{id:N}.pdf"; string path = GetSafePath(storedFileName);
        await using (FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) await file.CopyToAsync(stream, cancellationToken);
        try
        {
            await ValidatePdfSignatureAsync(path, cancellationToken);
            int pageCount = CountPages(path);
            if (pageCount == 0) throw new InvalidDataException("The PDF does not contain any pages.");
            DocumentEntity document = new() { Id = id, TenantId = _tenant.TenantId, OriginalFileName = Path.GetFileName(file.FileName), StoredFileName = storedFileName, StoragePath = _storagePath, FileSize = file.Length, UploadedAt = DateTimeOffset.UtcNow, PageCount = pageCount, Status = DocumentStatus.Pending, KnowledgeBase = await GetDefaultKnowledgeBaseAsync(cancellationToken) };
            _db.Documents.Add(document); _db.IndexingJobs.Add(new IndexingJobEntity { Id = Guid.NewGuid(), TenantId = _tenant.TenantId, Document = document, Status = DocumentStatus.Pending, CreatedAt = DateTimeOffset.UtcNow });
            await _db.SaveChangesAsync(cancellationToken); return ToMetadataValue(document);
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        DocumentEntity? document = await _db.Documents.FirstOrDefaultAsync(item => item.Id == id && item.TenantId == _tenant.TenantId, cancellationToken);
        try
        {
            if (document is null) throw new KeyNotFoundException("Document was not found.");
            _db.Documents.Remove(document);
            await _db.SaveChangesAsync(cancellationToken);
            TryDelete(GetSafePath(document.StoredFileName));
        }
        finally { gate.Release(); }
    }

    public bool TryGetFilePath(Guid id, out DocumentMetadata? metadata, out string? path)
    {
        DocumentEntity? document = _db.Documents.AsNoTracking().FirstOrDefault(item => item.Id == id && item.TenantId == _tenant.TenantId); metadata = document is null ? null : ToMetadataValue(document); path = document is null ? null : GetSafePath(document.StoredFileName); return metadata is not null && path is not null && File.Exists(path);
    }

    public async Task ReindexAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await _db.Documents.AnyAsync(item => item.Id == id && item.TenantId == _tenant.TenantId, cancellationToken)) throw new KeyNotFoundException("Document was not found.");
        if (await _db.IndexingJobs.AnyAsync(item => item.DocumentId == id && item.TenantId == _tenant.TenantId && (item.Status == DocumentStatus.Pending || item.Status == DocumentStatus.Processing), cancellationToken))
            return;
        _db.IndexingJobs.Add(new IndexingJobEntity { Id = Guid.NewGuid(), TenantId = _tenant.TenantId, DocumentId = id, Status = DocumentStatus.Pending, CreatedAt = DateTimeOffset.UtcNow }); await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task ProcessJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        IndexingJobEntity? job = await _db.IndexingJobs.Include(item => item.Document).FirstOrDefaultAsync(item => item.Id == jobId, cancellationToken);
        if (job?.Document is null) return;
        Guid id = job.DocumentId;
        SemaphoreSlim gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0)) return;
        try
        {
            DocumentEntity document = job.Document;
            document.Status = DocumentStatus.Processing;
            List<DocumentChunk> chunks = _chunking.SplitIntoChunks(_pdfReader.ExtractText(GetSafePath(document.StoredFileName)), document.OriginalFileName, _options.ChunkSize, _options.ChunkOverlap);
            if (chunks.Count == 0) throw new InvalidDataException("The PDF does not contain extractable text.");
            List<VectorRecord> records = [];
            foreach (DocumentChunk chunk in chunks)
                records.Add(new VectorRecord { DocumentId = id.ToString("D"), DocumentName = chunk.DocumentName, ChunkId = chunk.ChunkId, PageNumber = chunk.PageNumber, TotalChunks = chunk.TotalChunks, Content = chunk.Content, Embedding = await _embeddingProvider.GenerateEmbeddingAsync(chunk.Content, cancellationToken) });
             await _vectorStore.ReplaceDocumentAsync(id, job.TenantId, records, cancellationToken);
            document.ChunkCount = records.Count; document.Status = DocumentStatus.Indexed; document.Error = null;
            job.Status = DocumentStatus.Indexed; job.CompletedAt = DateTimeOffset.UtcNow; job.Error = null; job.NextAttemptAt = null;
            await _db.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Document indexed successfully. JobId={JobId} DocumentId={DocumentId} Chunks={ChunkCount}", jobId, id, records.Count);
        }
        catch (Exception exception)
        {
            await _db.DocumentChunks.Where(item => item.DocumentId == id && item.TenantId == job.TenantId).ExecuteDeleteAsync(CancellationToken.None);
            job.Error = exception.Message;
            job.Status = DocumentStatus.Failed;
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.Document.Status = DocumentStatus.Failed;
            job.Document.Error = exception.Message;
            await _db.SaveChangesAsync(CancellationToken.None);
            _logger.LogError(exception, "Document indexing failed for {DocumentId} JobId={JobId}", id, jobId);
            throw;
        }
        finally { gate.Release(); }
    }

    private async Task<KnowledgeBaseEntity> GetDefaultKnowledgeBaseAsync(CancellationToken cancellationToken) => await _db.KnowledgeBases.FirstOrDefaultAsync(item => item.Name == "Default" && item.TenantId == _tenant.TenantId, cancellationToken) ?? new KnowledgeBaseEntity { Id = Guid.NewGuid(), TenantId = _tenant.TenantId, Name = "Default", CreatedAt = DateTimeOffset.UtcNow };
    private static readonly System.Linq.Expressions.Expression<Func<DocumentEntity, DocumentMetadata>> ToMetadata = document => new DocumentMetadata { Id = document.Id, OriginalFileName = document.OriginalFileName, StoredFileName = document.StoredFileName, FileSize = document.FileSize, UploadedAt = document.UploadedAt, PageCount = document.PageCount, ChunkCount = document.ChunkCount, Status = document.Status, Error = document.Error };
    private static DocumentMetadata ToMetadataValue(DocumentEntity document) => new() { Id = document.Id, OriginalFileName = document.OriginalFileName, StoredFileName = document.StoredFileName, FileSize = document.FileSize, UploadedAt = document.UploadedAt, PageCount = document.PageCount, ChunkCount = document.ChunkCount, Status = document.Status, Error = document.Error };
    private static int CountPages(string path) { using PdfDocument pdf = PdfDocument.Open(path); return pdf.NumberOfPages; }
    private string GetSafePath(string fileName)
    {
        string root = Path.GetFullPath(_storagePath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(root, fileName));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The requested file path is outside the document storage directory.");
        return path;
    }

    private static string Resolve(string root, string path) => Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(root, path));
    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static async Task ValidatePdfSignatureAsync(string path, CancellationToken cancellationToken)
    {
        byte[] header = new byte[5];
        await using FileStream stream = File.OpenRead(path);
        int read = await stream.ReadAsync(header, cancellationToken);
        if (read < header.Length || !header.AsSpan().SequenceEqual("%PDF-"u8))
            throw new InvalidDataException("The uploaded file is not a valid PDF.");
    }
    private void ValidateUpload(IFormFile file) { if (file is null || file.Length == 0 || file.Length > _options.MaxUploadBytes || !string.Equals(Path.GetExtension(file.FileName), ".pdf", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("A valid non-empty PDF is required."); }
}
