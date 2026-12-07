using System.Reflection;
using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authorization;

namespace LargeDocumentRAG.Api.Controllers;

[ApiController]
[Authorize(Policy = "TenantAccess")]
[Route("api/settings")]
public sealed class SettingsController : ControllerBase
{
    private readonly RagOptions _ragOptions;
    private readonly DocumentOptions _documentOptions;
    private readonly RagChatService _ragChatService;
    private readonly OllamaReadinessState _readiness;

    public SettingsController(
        IOptions<RagOptions> ragOptions,
        IOptions<DocumentOptions> documentOptions,
        RagChatService ragChatService,
        OllamaReadinessState readiness)
    {
        _ragOptions = ragOptions.Value;
        _documentOptions = documentOptions.Value;
        _ragChatService = ragChatService;
        _readiness = readiness;
    }

    [HttpGet]
    public async Task<ActionResult<SettingsResponse>> Get(CancellationToken cancellationToken)
    {
        var readiness = _readiness.Snapshot();
        int vectorCount = await _ragChatService.GetVectorCountAsync();
        string version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "1.0.0";
        return Ok(new SettingsResponse(
            "AI Document Intelligence",
            version,
            readiness.ChatReady && readiness.EmbeddingReady ? "Connected" : "Degraded",
            readiness.ChatReady && readiness.EmbeddingReady,
            readiness.ChatReady,
            readiness.EmbeddingReady,
            _ragOptions.ChatModel,
            _ragOptions.EmbeddingModel,
            _ragOptions.KeepAlive,
            _ragOptions.NumPredict,
            _ragOptions.NumThread,
            _ragOptions.TopK,
            _ragOptions.ContextCharactersPerChunk,
            _documentOptions.MaxUploadBytes,
            _documentOptions.StoragePath,
            vectorCount));
    }
}
