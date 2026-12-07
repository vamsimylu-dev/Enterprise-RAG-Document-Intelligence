using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authorization;

namespace LargeDocumentRAG.Api.Controllers;

[ApiController]
[Authorize(Policy = "TenantAccess")]
[Route("api/health")]
public sealed class HealthController : ControllerBase
{
    private readonly RagChatService _ragChatService;
    private readonly OllamaReadinessState _readiness;

    public HealthController(
        RagChatService ragChatService,
        OllamaReadinessState readiness)
    {
        _ragChatService = ragChatService;
        _readiness = readiness;
    }

    [HttpGet]
    public async Task<ActionResult<HealthResponse>> Get(CancellationToken cancellationToken)
    {
        var readiness = _readiness.Snapshot();
        int vectorCount = await _ragChatService.GetVectorCountAsync();
        bool vectors = vectorCount > 0;
        bool ollama = readiness.ChatReady && readiness.EmbeddingReady;
        var response = new HealthResponse(
            ollama && vectors ? "Healthy" : "Degraded",
            ollama,
            vectors,
            vectorCount,
            readiness.ChatReady,
            readiness.EmbeddingReady,
            readiness.LastError,
            readiness.LastWarmupDuration?.TotalMilliseconds);

        return ollama && vectors ? Ok(response) : StatusCode(StatusCodes.Status503ServiceUnavailable, response);
    }
}
