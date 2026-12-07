namespace LargeDocumentRAG.Api.Configuration;

public sealed class RagOptions
{
    public const string SectionName = "Rag";

    public string OllamaUrl { get; set; } = "http://localhost:11434/";

    public string EmbeddingModel { get; set; } = "qwen3-embedding:0.6b";

    public string ChatModel { get; set; } = "qwen3.5:4b";

    public string VectorsPath { get; set; } = "../vectors.json";

    public int TopK { get; set; } = 3;

    public int NumPredict { get; set; } = 192;

    public int NumThread { get; set; } = 8;

    public int MaxConcurrentOllamaRequests { get; set; } = 1;

    public string KeepAlive { get; set; } = "10m";

    public int WarmupRetryCount { get; set; } = 3;

    public int WarmupRetryDelaySeconds { get; set; } = 5;

    public int WarmupTimeoutSeconds { get; set; } = 60;

    public int ContextCharactersPerChunk { get; set; } = 1800;
}
