namespace LargeDocumentRAG.Api.DTOs;

public sealed record ChatResponse(string Answer, IReadOnlyList<SourceDto> Sources);
