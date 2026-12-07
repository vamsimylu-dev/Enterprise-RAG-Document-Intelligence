
namespace LargeDocumentRAG.Services;

public interface IEmbeddingProvider
{
    Task<float[]> GenerateEmbeddingAsync(string text);

    Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken);
}
