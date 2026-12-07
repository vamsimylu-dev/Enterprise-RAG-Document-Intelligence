namespace LargeDocumentRAG.Api.Configuration;

public sealed class DocumentOptions
{
    public const string SectionName = "Documents";

    public string StoragePath { get; set; } = "../documents/uploads";

    public string MetadataPath { get; set; } = "../documents/metadata.json";

    public long MaxUploadBytes { get; set; } = 25 * 1024 * 1024;

    public int ChunkSize { get; set; } = 1000;

    public int ChunkOverlap { get; set; } = 200;
}
