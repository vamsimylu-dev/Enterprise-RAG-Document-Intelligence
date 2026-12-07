
namespace LargeDocumentRAG.Models;

public class SearchResult
{
    public VectorRecord Record { get; set; } = new();

    public double SimilarityScore { get; set; }
}
