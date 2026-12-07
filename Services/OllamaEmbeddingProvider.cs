
using System.Net.Http.Json;
using LargeDocumentRAG.Models;

namespace LargeDocumentRAG.Services;

public class OllamaEmbeddingProvider : IEmbeddingProvider
{
    private readonly HttpClient _httpClient;
    private readonly string _model;
    private readonly string _keepAlive;

    public OllamaEmbeddingProvider(
        HttpClient httpClient,
        string model = "qwen3-embedding:0.6b",
        string keepAlive = "30m")
    {
        _httpClient = httpClient;
        _model = model;
        _keepAlive = keepAlive;
    }

    public Task<float[]> GenerateEmbeddingAsync(string text) =>
        GenerateEmbeddingAsync(text, CancellationToken.None);

    public async Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Text cannot be empty.");

        var request = new
        {
            model = _model,
            input = text,
            keep_alive = _keepAlive
        };

        using var response = await _httpClient.PostAsJsonAsync(
            "api/embed", request, cancellationToken);

        response.EnsureSuccessStatusCode();

        var result = await response.Content
            .ReadFromJsonAsync<EmbeddingResponse>(cancellationToken);

        var embedding = result?.Embeddings.FirstOrDefault();

        if (embedding == null || embedding.Length != 1024)
        {
            throw new InvalidOperationException(
                "Invalid embedding returned by Ollama.");
        }

        return embedding;
    }

    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        await GenerateEmbeddingAsync("warm-up", cancellationToken);
    }
}
