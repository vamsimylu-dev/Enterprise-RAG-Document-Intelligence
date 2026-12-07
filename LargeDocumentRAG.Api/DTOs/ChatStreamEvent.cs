namespace LargeDocumentRAG.Api.DTOs;

public sealed record ChatStreamEvent(
    string Type,
    string? Text = null,
    IReadOnlyList<SourceDto>? Sources = null,
    string? Error = null);
