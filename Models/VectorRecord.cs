
namespace LargeDocumentRAG.Models;

public class VectorRecord
{
    public string? DocumentId { get; set; }

    public string DocumentName { get; set; } = "";

    public int ChunkId { get; set; }

    public int PageNumber { get; set; }

    public int TotalChunks { get; set; }

    public string Content { get; set; } = "";

    public float[] Embedding { get; set; } = Array.Empty<float>();
}
