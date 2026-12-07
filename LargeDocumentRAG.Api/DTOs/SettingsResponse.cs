namespace LargeDocumentRAG.Api.DTOs;

public sealed record SettingsResponse(
    string ApplicationName,
    string ApplicationVersion,
    string ApiStatus,
    bool OllamaReady,
    bool ChatModelReady,
    bool EmbeddingModelReady,
    string ChatModel,
    string EmbeddingModel,
    string KeepAlive,
    int NumPredict,
    int NumThread,
    int TopK,
    int ContextCharactersPerChunk,
    long MaxUploadBytes,
    string DocumentStoragePath,
    int VectorCount);
