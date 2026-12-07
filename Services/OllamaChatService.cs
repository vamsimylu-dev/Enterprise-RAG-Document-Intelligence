using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Diagnostics;
using LargeDocumentRAG.Models;

namespace LargeDocumentRAG.Services;

public class OllamaChatService
{
    private const string SystemPrompt = "Use only CONTEXT to answer. If the answer is not in CONTEXT, say: The provided documents do not contain this information. Be concise and mention document/page when supported.";
    private readonly HttpClient _httpClient;
    private readonly string _model;
    private readonly string _keepAlive;
    private readonly int _numPredict;
    private readonly int _numThread;
    private readonly Action<string> _log;
    private readonly SemaphoreSlim _generationGate;

    public OllamaChatService(
        HttpClient httpClient,
        string model = "qwen3.5:4b",
        string keepAlive = "10m",
        int numPredict = 256,
        int numThread = 0,
        int maxConcurrentRequests = 1,
        Action<string>? log = null)
    {
        _httpClient = httpClient;
        _model = model;
        _keepAlive = keepAlive;
        _numPredict = numPredict;
        _numThread = Math.Max(0, numThread);
        _log = log ?? (_ => { });
        _generationGate = new SemaphoreSlim(Math.Max(1, maxConcurrentRequests));
    }

    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        await _generationGate.WaitAsync(cancellationToken);
        try
        {
        var request = new
        {
            model = _model,
            stream = false,
            think = false,
            keep_alive = _keepAlive,
            options = new { num_predict = 1, num_thread = _numThread },
            messages = new[] { new { role = "user", content = "Reply with OK." } }
        };

        using HttpResponseMessage response = await _httpClient.PostAsJsonAsync(
            "api/chat", request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await response.Content.ReadFromJsonAsync<OllamaChatResponse>(cancellationToken);
        }
        finally
        {
            _generationGate.Release();
        }
    }

    public async Task<string> GenerateAnswerAsync(
        string question,
        string context,
        CancellationToken cancellationToken = default)
    {
        await _generationGate.WaitAsync(cancellationToken);
        try
        {
        var request = new
        {
            model = _model,
            stream = false,
            think = false,
            keep_alive = _keepAlive,
            options = new { num_predict = _numPredict, num_thread = _numThread },
            messages = new[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = $"CONTEXT:\n{context}\n\nQUESTION:\n{question}" }
            }
        };

        using var response = await _httpClient.PostAsJsonAsync(
            "api/chat",
            request,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var result = await response.Content
            .ReadFromJsonAsync<OllamaChatResponse>(cancellationToken);

        return result?.Message.Content
            ?? "No answer was generated.";
        }
        finally
        {
            _generationGate.Release();
        }
    }

    public async IAsyncEnumerable<string> StreamAnswerAsync(
        string question,
        string context,
        string requestId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await _generationGate.WaitAsync(cancellationToken);
        try
        {
        string systemPrompt = SystemPrompt;
        string userPrompt = $"CONTEXT:\n{context}\n\nQUESTION:\n{question}";
        var request = new
        {
            model = _model,
            stream = true,
            think = false,
            keep_alive = _keepAlive,
            options = new { num_predict = _numPredict, num_thread = _numThread },
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };

        int promptCharacters = systemPrompt.Length + userPrompt.Length;
        Stopwatch generationTimer = Stopwatch.StartNew();
        _log($"Ollama streaming request started requestId={requestId} model={_model} promptChars={promptCharacters} contextChars={context.Length} requestedOutputTokens={_numPredict}");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/chat")
        {
            Content = JsonContent.Create(request)
        };
        using HttpResponseMessage response = await _httpClient.SendAsync(
            httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        double responseHeadersElapsedMs = generationTimer.Elapsed.TotalMilliseconds;
        _log($"Ollama response headers received requestId={requestId} elapsedMs={responseHeadersElapsedMs:F2}");
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        bool firstToken = true;
        double? firstTokenElapsedMs = null;

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            using JsonDocument document = JsonDocument.Parse(line);
            if (document.RootElement.TryGetProperty("message", out JsonElement message) &&
                message.TryGetProperty("content", out JsonElement content))
            {
                string text = content.GetString() ?? string.Empty;
                if (text.Length > 0)
                {
                    if (firstToken)
                    {
                        firstToken = false;
                        firstTokenElapsedMs = generationTimer.Elapsed.TotalMilliseconds;
                        _log($"Ollama first token received requestId={requestId} elapsedMs={firstTokenElapsedMs.Value:F2} headersToFirstTokenMs={firstTokenElapsedMs.Value - responseHeadersElapsedMs:F2}");
                    }
                    yield return text;
                }
            }

            if (document.RootElement.TryGetProperty("done", out JsonElement done) && done.GetBoolean())
            {
                LogGenerationMetrics(document.RootElement, requestId, generationTimer, firstTokenElapsedMs);
                yield break;
            }
        }
        }
        finally
        {
            _generationGate.Release();
        }
    }

    private void LogGenerationMetrics(
        JsonElement root,
        string requestId,
        Stopwatch generationTimer,
        double? firstTokenElapsedMs)
    {
        long? promptEvalCount = GetInt64(root, "prompt_eval_count");
        long? evalCount = GetInt64(root, "eval_count");
        long? promptEvalDuration = GetInt64(root, "prompt_eval_duration");
        long? evalDuration = GetInt64(root, "eval_duration");
        long? totalDuration = GetInt64(root, "total_duration");
        double? tokensPerSecond = evalCount.HasValue && evalDuration is > 0
            ? evalCount.Value / (evalDuration.Value / 1_000_000_000d)
            : null;

        _log($"Ollama generation completed requestId={requestId} totalGenerationMs={generationTimer.Elapsed.TotalMilliseconds:F2} firstTokenElapsedMs={(firstTokenElapsedMs?.ToString("F2") ?? "unknown")} promptEvalTokens={promptEvalCount?.ToString() ?? "unknown"} generatedTokens={evalCount?.ToString() ?? "unknown"} promptEvalMs={ToMilliseconds(promptEvalDuration)} evalMs={ToMilliseconds(evalDuration)} ollamaTotalMs={ToMilliseconds(totalDuration)} tokensPerSecond={(tokensPerSecond?.ToString("F2") ?? "unknown")}");
    }

    private static long? GetInt64(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out JsonElement value) && value.TryGetInt64(out long number)
            ? number
            : null;

    private static string ToMilliseconds(long? nanoseconds) =>
        nanoseconds.HasValue ? (nanoseconds.Value / 1_000_000d).ToString("F2") : "unknown";
}