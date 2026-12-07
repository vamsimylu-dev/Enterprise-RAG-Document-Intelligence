using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Models;
using LargeDocumentRAG.Services;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using LargeDocumentRAG.Api.Security;

namespace LargeDocumentRAG.Api.Services;

public sealed class RagChatService
{
    private readonly double _minimumSimilarity;
    private const string NoInformationAnswer = "The provided documents do not contain this information.";
    private readonly IEmbeddingProvider _embeddingProvider;
    private readonly OllamaChatService _chatService;
    private readonly VectorStoreService _vectorStore;
    private readonly ILogger<RagChatService> _logger;
    private readonly int _topK;
    private readonly SemaphoreSlim _recordsLock = new(1, 1);
    private List<VectorRecord>? _records;
    private string? _recordsVersion;
    private readonly ConcurrentDictionary<string, (string Version, ChatResponse Response)> _answerCache = new();
    private readonly ConcurrentDictionary<string, (string Version, float[] Embedding)> _embeddingCache = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<float[]>>> _embeddingInFlight = new();
    private readonly int _contextCharactersPerChunk;
    private readonly ITenantContext _tenant;

    public RagChatService(
        IEmbeddingProvider embeddingProvider,
        OllamaChatService chatService,
        VectorStoreService vectorStore,
        IConfiguration configuration,
        ILogger<RagChatService> logger,
        ITenantContext tenant)
    {
        _embeddingProvider = embeddingProvider;
        _chatService = chatService;
        _vectorStore = vectorStore;
        _logger = logger;
        _tenant = tenant;
        _topK = Math.Max(1, configuration.GetValue("Rag:TopK", 3));
        _contextCharactersPerChunk = Math.Max(500, configuration.GetValue("Rag:ContextCharactersPerChunk", 1800));
_minimumSimilarity = Math.Clamp(
    configuration.GetValue("Rag:MinimumSimilarity", 0.50),
    0.0,
    1.0);
    }

    public async Task<ChatResponse> AskAsync(string question, CancellationToken cancellationToken)
    {
        Stopwatch total = Stopwatch.StartNew();
        string version = _vectorStore.GetVersion();
        string cacheKey = question.Trim().ToUpperInvariant();
        if (_answerCache.TryGetValue(cacheKey, out var cached) && cached.Version == version)
        {
            _logger.LogInformation("RAG cache hit in {TotalMs} ms", total.Elapsed.TotalMilliseconds);
            return cached.Response;
        }

        Stopwatch embeddingTimer = Stopwatch.StartNew();
        float[] queryEmbedding;
        if (_embeddingCache.TryGetValue(cacheKey, out var cachedEmbedding) && cachedEmbedding.Version == version)
            queryEmbedding = cachedEmbedding.Embedding;
        else
            queryEmbedding = await GetEmbeddingAsync(cacheKey, version, question, cancellationToken);
        embeddingTimer.Stop();
        Stopwatch searchTimer = Stopwatch.StartNew();

var results = await _vectorStore.SearchAsync(
    queryEmbedding,
    _tenant.TenantId,
    _topK,
    cancellationToken);

foreach (var result in results)
{
    _logger.LogInformation(
        "RAG diagnostic: similarity={SimilarityScore:F4}, document={DocumentName}, page={PageNumber}",
        result.SimilarityScore,
        result.Record.DocumentName,
        result.Record.PageNumber);
}

searchTimer.Stop();
results = results
    .Where(result => result.SimilarityScore >= _minimumSimilarity)
    .ToList();

if (results.Count == 0)
{
    ChatResponse fallback = new(NoInformationAnswer, Array.Empty<SourceDto>());
    _answerCache[cacheKey] = (version, fallback);
    return fallback;
}


        Stopwatch contextTimer = Stopwatch.StartNew();
        string context = BuildContext(results, out int contextPartCount);
        contextTimer.Stop();

        _logger.LogInformation(
            "Generating RAG answer for question using {ResultCount} retrieved chunks",
            results.Count);

        Stopwatch generationTimer = Stopwatch.StartNew();
        string answer = await _chatService.GenerateAnswerAsync(question, context, cancellationToken);
        generationTimer.Stop();
        var sources = results
            .Select(result => new SourceDto(
                result.Record.DocumentName,
                result.Record.PageNumber,
                Math.Round(result.SimilarityScore * 100, 2)))
            .ToList();

        ChatResponse response = new(answer, sources);
        _answerCache[cacheKey] = (version, response);
        total.Stop();
        _logger.LogInformation(
            "RAG timings total={TotalMs} embedding={EmbeddingMs} vectorSearch={SearchMs} context={ContextMs} generation={GenerationMs}",
            total.Elapsed.TotalMilliseconds, embeddingTimer.Elapsed.TotalMilliseconds,
            searchTimer.Elapsed.TotalMilliseconds, contextTimer.Elapsed.TotalMilliseconds,
            generationTimer.Elapsed.TotalMilliseconds);
        return response;
    }

    public async IAsyncEnumerable<ChatStreamEvent> AskStreamAsync(
        string question,
        string requestId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Stopwatch total = Stopwatch.StartNew();
        string version = _vectorStore.GetVersion();
        string cacheKey = question.Trim().ToUpperInvariant();
        if (_answerCache.TryGetValue(cacheKey, out var cached) && cached.Version == version)
        {
            yield return new ChatStreamEvent("token", cached.Response.Answer);
            yield return new ChatStreamEvent("sources", Sources: cached.Response.Sources);
            yield return new ChatStreamEvent("done");
            yield break;
        }

        Stopwatch embeddingTimer = Stopwatch.StartNew();
        _logger.LogInformation("Embedding generation started requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
        float[] embedding = _embeddingCache.TryGetValue(cacheKey, out var cachedEmbedding) && cachedEmbedding.Version == version
            ? cachedEmbedding.Embedding
            : await GetEmbeddingAsync(cacheKey, version, question, cancellationToken);
        _logger.LogInformation("Embedding generation completed requestId={RequestId} elapsedMs={ElapsedMs} durationMs={DurationMs}", requestId, total.Elapsed.TotalMilliseconds, embeddingTimer.Elapsed.TotalMilliseconds);
        _logger.LogInformation("RAG retrieval started requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
        Stopwatch searchTimer = Stopwatch.StartNew();
        var results = await _vectorStore.SearchAsync(embedding, _tenant.TenantId, _topK, cancellationToken);
results = results
    .Where(result => result.SimilarityScore >= _minimumSimilarity)
    .ToList();

if (results.Count == 0)
{
    ChatResponse fallback = new(NoInformationAnswer, Array.Empty<SourceDto>());
    _answerCache[cacheKey] = (version, fallback);

    yield return new ChatStreamEvent("token", fallback.Answer);
    yield return new ChatStreamEvent("sources", Sources: fallback.Sources);
    yield return new ChatStreamEvent("done");
    yield break;
}
foreach (var result in results)
{
    _logger.LogInformation(
        "RAG diagnostic: requestId={RequestId}, similarity={SimilarityScore:F4}, document={DocumentName}, page={PageNumber}",
        requestId,
        result.SimilarityScore,
        result.Record.DocumentName,
        result.Record.PageNumber);
}
        _logger.LogInformation("Vector search completed requestId={RequestId} elapsedMs={ElapsedMs} durationMs={DurationMs} chunks={ChunkCount}", requestId, total.Elapsed.TotalMilliseconds, searchTimer.Elapsed.TotalMilliseconds, results.Count);
        string context = BuildContext(results, out int contextPartCount);
        _logger.LogInformation(
            "RAG retrieval completed requestId={RequestId} elapsedMs={ElapsedMs} questionChars={QuestionChars} contextChars={ContextChars} retrievedChunks={ChunkCount}",
            requestId, total.Elapsed.TotalMilliseconds, question.Length, context.Length, contextPartCount);
        var sources = results.Select(result => new SourceDto(result.Record.DocumentName, result.Record.PageNumber, Math.Round(result.SimilarityScore * 100, 2))).ToList();
        StringBuilder answer = new();
        _logger.LogInformation("Ollama request started requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
        await foreach (string token in _chatService.StreamAnswerAsync(question, context, requestId, cancellationToken))
        {
            answer.Append(token);
            yield return new ChatStreamEvent("token", token);
        }

        ChatResponse response = new(answer.ToString(), sources);
        _answerCache[cacheKey] = (version, response);
        yield return new ChatStreamEvent("sources", Sources: sources);
        yield return new ChatStreamEvent("done");
        _logger.LogInformation("RAG stream completed requestId={RequestId} totalMs={TotalMs}", requestId, total.Elapsed.TotalMilliseconds);
    }

    public async Task<List<string>> GetDocumentNamesAsync()
    {
        List<VectorRecord> records = await GetRecordsAsync(_vectorStore.GetVersion());
        return records
            .Select(record => record.DocumentName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name)
            .ToList();
    }

    public async Task<int> GetVectorCountAsync() => await _vectorStore.CountAsync(_tenant.TenantId, CancellationToken.None);

    private async Task<List<VectorRecord>> GetRecordsAsync(string version)
    {
        if (_records is not null && _recordsVersion == version)
            return _records;

        await _recordsLock.WaitAsync();
        try
        {
            if (_records is null || _recordsVersion != version)
            {
                _records = await LoadRecordsAsync();
                _recordsVersion = version;
                _answerCache.Clear();
                _embeddingCache.Clear();
                _embeddingInFlight.Clear();
            }
            return _records;
        }
        finally
        {
            _recordsLock.Release();
        }
    }

    private async Task<List<VectorRecord>> LoadRecordsAsync()
    {
        List<VectorRecord> records = await _vectorStore.LoadAsync(_tenant.TenantId);
        _logger.LogInformation("Loaded {VectorCount} vectors for the RAG API", records.Count);
        return records;
    }

    private async Task<float[]> GetEmbeddingAsync(
        string cacheKey,
        string version,
        string question,
        CancellationToken cancellationToken)
    {
        Lazy<Task<float[]>> pending = _embeddingInFlight.GetOrAdd(
            cacheKey,
            _ => new Lazy<Task<float[]>>(
                () => _embeddingProvider.GenerateEmbeddingAsync(question),
                LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            float[] embedding = await pending.Value.WaitAsync(cancellationToken);
            _embeddingCache[cacheKey] = (version, embedding);
            return embedding;
        }
        finally
        {
            if (pending.IsValueCreated && pending.Value.IsCompleted)
                _embeddingInFlight.TryRemove(new KeyValuePair<string, Lazy<Task<float[]>>>(cacheKey, pending));
        }
    }

    private string BuildContext(IReadOnlyList<SearchResult> results, out int contextPartCount)
    {
        HashSet<string> contextKeys = new(StringComparer.Ordinal);
        List<string> contextParts = results
            .Select(result =>
            {
                string content = result.Record.Content[..Math.Min(result.Record.Content.Length, _contextCharactersPerChunk)];
                string key = $"{result.Record.DocumentName}\u001f{result.Record.PageNumber}\u001f{content}";
                return (Key: key, Text: $"Document: {result.Record.DocumentName}\nPage: {result.Record.PageNumber}\nContent: {content}");
            })
            .Where(item => contextKeys.Add(item.Key))
            .Select(item => item.Text)
            .ToList();

        contextPartCount = contextParts.Count;
        return string.Join("\n\n", contextParts);
    }
}
