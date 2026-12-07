namespace LargeDocumentRAG.Api.DTOs;

public sealed record SourceDto(string Document, int PageNumber, double Similarity);
