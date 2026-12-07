
namespace LargeDocumentRAG.Models;

public class DocumentChunk
{
    public string DocumentName { get; set; } = "";

    public int ChunkId { get; set; }

    public int PageNumber { get; set; }

    public string Content { get; set; } = "";

    public int TotalChunks { get; set; }
}
