using System.Diagnostics;
using System.Net.Http.Json;
using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Services;
using Microsoft.Extensions.Options;

namespace LargeDocumentRAG.Api.Services;

public sealed class OllamaWarmupService : IHostedService
{
    private readonly OllamaChatService _chatService;
    private readonly OllamaEmbeddingProvider _embeddingProvider;
    private readonly OllamaReadinessState _readiness;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly RagOptions _options;
    private readonly ILogger<OllamaWarmupService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public OllamaWarmupService(
        OllamaChatService chatService,
        OllamaEmbeddingProvider embeddingProvider,
        OllamaReadinessState readiness,
        IHttpClientFactory httpClientFactory,
        IOptions<RagOptions> options,
        ILogger<OllamaWarmupService> logger)
    {
        _chatService = chatService;
        _embeddingProvider = embeddingProvider;
        _readiness = readiness;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            _logger.LogWarning("Ollama warm-up is already running");
            return;
        }

        try
        {
            Stopwatch total = Stopwatch.StartNew();
            _readiness.BeginAttempt();
            int attempts = Math.Max(1, _options.WarmupRetryCount);

            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    _logger.LogInformation("Starting Ollama warm-up attempt {Attempt}/{Attempts}", attempt, attempts);
                    await WarmupModelsAsync(cancellationToken);
                    total.Stop();
                    _readiness.SetReady(total.Elapsed);
                    await LogLoadedModelsAsync(cancellationToken);
                    _logger.LogInformation(
                        "Ollama warm-up completed successfully in {TotalMs} ms; chat model {ChatModel} and embedding model {EmbeddingModel} are ready",
                        total.Elapsed.TotalMilliseconds, _options.ChatModel, _options.EmbeddingModel);
                    return;
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
                {
                    _readiness.SetFailure(exception, total.Elapsed);
                    _logger.LogWarning(exception, "Ollama warm-up attempt {Attempt}/{Attempts} failed after {ElapsedMs} ms", attempt, attempts, total.Elapsed.TotalMilliseconds);
                    if (attempt < attempts)
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.WarmupRetryDelaySeconds)), cancellationToken);
                }
            }

            total.Stop();
            _logger.LogError("Ollama is not ready after {Attempts} warm-up attempts; chat traffic will remain unavailable. Total duration: {TotalMs} ms", attempts, total.Elapsed.TotalMilliseconds);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task WarmupModelsAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.WarmupTimeoutSeconds)));
        CancellationToken warmupToken = timeout.Token;
        Stopwatch chatTimer = Stopwatch.StartNew();
        _logger.LogInformation("Warming up chat model {Model}", _options.ChatModel);
        await _chatService.WarmUpAsync(warmupToken);
        _readiness.SetChatReady(true);
        _logger.LogInformation("Chat model {Model} warm-up succeeded in {DurationMs} ms", _options.ChatModel, chatTimer.Elapsed.TotalMilliseconds);

        Stopwatch embeddingTimer = Stopwatch.StartNew();
        _logger.LogInformation("Warming up embedding model {Model}", _options.EmbeddingModel);
        await _embeddingProvider.WarmUpAsync(warmupToken);
        _readiness.SetEmbeddingReady(true);
        _logger.LogInformation("Embedding model {Model} warm-up succeeded in {DurationMs} ms", _options.EmbeddingModel, embeddingTimer.Elapsed.TotalMilliseconds);
    }

    private async Task LogLoadedModelsAsync(CancellationToken cancellationToken)
    {
        try
        {
            HttpClient client = _httpClientFactory.CreateClient("Ollama");
            OllamaProcessResponse? response = await client.GetFromJsonAsync<OllamaProcessResponse>("api/ps", cancellationToken);
            string[] loaded = response?.Models?.Select(model => model.Name).Where(name => !string.IsNullOrWhiteSpace(name)).ToArray() ?? Array.Empty<string>();
            bool bothLoaded = loaded.Contains(_options.ChatModel, StringComparer.OrdinalIgnoreCase) &&
                              loaded.Contains(_options.EmbeddingModel, StringComparer.OrdinalIgnoreCase);
            _logger.LogInformation("Ollama model availability: chatReady={ChatReady}, embeddingReady={EmbeddingReady}, bothLoaded={BothLoaded}, loadedModels={LoadedModels}", true, true, bothLoaded, string.Join(", ", loaded));
            if (!bothLoaded)
                _logger.LogWarning("Warm-up succeeded, but Ollama /api/ps did not report both models loaded simultaneously. Ollama may evict one model due to available memory.");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(exception, "Unable to inspect Ollama loaded-model state through /api/ps");
        }
    }

    private sealed class OllamaProcessResponse
    {
        public List<OllamaProcess>? Models { get; set; }
    }

    private sealed class OllamaProcess
    {
        public string Name { get; set; } = string.Empty;
    }
}
