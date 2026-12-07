using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Api.Services;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;

namespace LargeDocumentRAG.Api.Controllers;

[ApiController]
[Authorize(Policy = "TenantAccess")]
[Route("api/chat")]
public sealed class ChatController : ControllerBase
{
    private readonly RagChatService _ragChatService;
    private readonly ILogger<ChatController> _logger;
    private readonly OllamaReadinessState _readiness;

    public ChatController(
        RagChatService ragChatService,
        ILogger<ChatController> logger,
        OllamaReadinessState readiness)
    {
        _ragChatService = ragChatService;
        _logger = logger;
        _readiness = readiness;
    }

    [HttpPost("ask")]
    [ProducesResponseType(typeof(ChatResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ChatResponse>> Ask(
        [FromBody] ChatRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Question))
            return BadRequest(new { message = "Question cannot be empty." });

        if (!_readiness.IsReady)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Ollama models are warming up or unavailable. Check /api/health." });

        ChatResponse response = await _ragChatService.AskAsync(
            request.Question.Trim(),
            cancellationToken);

        return Ok(response);
    }

    [HttpPost("stream")]
    public async Task Stream([FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Question))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!_readiness.IsReady)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await Response.WriteAsJsonAsync(new { message = "Ollama models are warming up or unavailable. Check /api/health." }, cancellationToken);
            return;
        }

        Stopwatch total = Stopwatch.StartNew();
        string requestId = Request.Headers.TryGetValue("X-Request-ID", out var headerId)
            ? headerId.ToString()
            : HttpContext.TraceIdentifier;
        _logger.LogInformation("SSE request received requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache, no-store";
        Response.Headers.Append("X-Accel-Buffering", "no");
        await Response.StartAsync(cancellationToken);
        _logger.LogInformation("SSE response headers sent requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);

        async Task WriteEventAsync(ChatStreamEvent item)
        {
            await Response.WriteAsync($"data: {JsonSerializer.Serialize(item)}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }

        try
        {
            bool firstTokenFlushed = false;
            await WriteEventAsync(new ChatStreamEvent("connected", Text: "connected"));
            _logger.LogInformation("SSE connection established requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
            await foreach (ChatStreamEvent item in _ragChatService.AskStreamAsync(request.Question.Trim(), requestId, cancellationToken))
            {
                await WriteEventAsync(item);
                if (item.Type == "token" && !firstTokenFlushed)
                {
                    firstTokenFlushed = true;
                    _logger.LogInformation("First SSE token flushed requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("SSE client disconnected requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "SSE request failed requestId={RequestId} elapsedMs={ElapsedMs}", requestId, total.Elapsed.TotalMilliseconds);
            await WriteEventAsync(new ChatStreamEvent("error", Error: "The request failed while generating an answer."));
        }
        finally
        {
            _logger.LogInformation("SSE response completed requestId={RequestId} totalMs={TotalMs}", requestId, total.Elapsed.TotalMilliseconds);
        }
    }
}
