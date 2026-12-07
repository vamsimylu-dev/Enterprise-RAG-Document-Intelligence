namespace LargeDocumentRAG.Api.Models;

public sealed class DocumentMetadata
{
    public Guid Id { get; set; }

    public string OriginalFileName { get; set; } = string.Empty;

    public string StoredFileName { get; set; } = string.Empty;

    public long FileSize { get; set; }

    public DateTimeOffset UploadedAt { get; set; }

    public int PageCount { get; set; }

    public int ChunkCount { get; set; }

    public DocumentStatus Status { get; set; }

    public string? Error { get; set; }
}
