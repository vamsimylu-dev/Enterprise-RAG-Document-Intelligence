namespace LargeDocumentRAG.Api.DTOs;

public sealed record DocumentDto(
    Guid Id,
    string OriginalFileName,
    long FileSize,
    DateTimeOffset UploadedAt,
    int PageCount,
    int ChunkCount,
    string Status,
    string? Error);
