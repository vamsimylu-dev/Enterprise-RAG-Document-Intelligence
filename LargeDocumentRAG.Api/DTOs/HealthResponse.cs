namespace LargeDocumentRAG.Api.DTOs;

public sealed record HealthResponse(
    string Status,
    bool Ollama,
    bool Vectors,
    int VectorCount,
    bool ChatModelReady,
    bool EmbeddingModelReady,
    string? LastWarmupError,
    double? LastWarmupDurationMs);
