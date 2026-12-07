
using System.Text.Json.Serialization;

namespace LargeDocumentRAG.Models;

public class EmbeddingResponse
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("embeddings")]
    public List<float[]> Embeddings { get; set; } = new();
}
