namespace LargeDocumentRAG.Api.Services;

public sealed class OllamaReadinessState
{
    private readonly object _sync = new();
    private bool _chatReady;
    private bool _embeddingReady;
    private string? _lastError;
    private DateTimeOffset? _lastAttemptUtc;
    private TimeSpan? _lastWarmupDuration;

    public bool IsReady
    {
        get
        {
            lock (_sync)
                return _chatReady && _embeddingReady;
        }
    }

    public (bool ChatReady, bool EmbeddingReady, string? LastError, DateTimeOffset? LastAttemptUtc, TimeSpan? LastWarmupDuration) Snapshot()
    {
        lock (_sync)
            return (_chatReady, _embeddingReady, _lastError, _lastAttemptUtc, _lastWarmupDuration);
    }

    public void BeginAttempt()
    {
        lock (_sync)
        {
            _chatReady = false;
            _embeddingReady = false;
            _lastError = null;
            _lastAttemptUtc = DateTimeOffset.UtcNow;
        }
    }

    public void SetChatReady(bool ready)
    {
        lock (_sync)
            _chatReady = ready;
    }

    public void SetEmbeddingReady(bool ready)
    {
        lock (_sync)
            _embeddingReady = ready;
    }

    public void SetFailure(Exception exception, TimeSpan duration)
    {
        lock (_sync)
        {
            _lastError = exception.Message;
            _lastWarmupDuration = duration;
        }
    }

    public void SetReady(TimeSpan duration)
    {
        lock (_sync)
        {
            _chatReady = true;
            _embeddingReady = true;
            _lastError = null;
            _lastWarmupDuration = duration;
        }
    }
}
