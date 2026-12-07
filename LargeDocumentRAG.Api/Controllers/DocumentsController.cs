using LargeDocumentRAG.Api.Models;
using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace LargeDocumentRAG.Api.Controllers;

[ApiController]
[Authorize(Policy = "TenantAccess")]
[Route("api/documents")]
public sealed class DocumentsController : ControllerBase
{
    private readonly DocumentManagementService _documents;
    private readonly ILogger<DocumentsController> _logger;

    public DocumentsController(DocumentManagementService documents, ILogger<DocumentsController> logger)
    {
        _documents = documents;
        _logger = logger;
    }

    [HttpPost("{id:guid}/reindex")]
    public async Task<IActionResult> Reindex(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await _documents.ReindexAsync(id, cancellationToken);
            return Accepted();
        }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    [HttpPost]
    public async Task<ActionResult<DocumentDto>> Upload(IFormFile file, CancellationToken cancellationToken)
    {
        try
        {
            DocumentMetadata document = await _documents.CreateAsync(file, cancellationToken);
            return Accepted(ToDto(document));
        }
        catch (InvalidDataException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            _logger.LogError(exception, "Document upload failed");
            return Problem("The document could not be uploaded.", statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DocumentDto>>> List(CancellationToken cancellationToken)
    {
        IReadOnlyList<DocumentMetadata> documents = await _documents.ListAsync(cancellationToken);
        return Ok(documents.Select(ToDto).ToArray());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DocumentDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        DocumentMetadata? document = await _documents.GetAsync(id, cancellationToken);
        return document is null ? NotFound() : Ok(ToDto(document));
    }

    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> File(Guid id, CancellationToken cancellationToken)
    {
        DocumentMetadata? document = await _documents.GetAsync(id, cancellationToken);
        _logger.LogInformation("Document file request. DocumentId={DocumentId} MetadataFound={MetadataFound}", id, document is not null);
        if (!_documents.TryGetFilePath(id, out document, out string? path) || document is null || path is null)
        {
            _logger.LogWarning("Document file request returned 404. DocumentId={DocumentId}", id);
            return NotFound();
        }
        _logger.LogInformation("Document file resolved. DocumentId={DocumentId} PhysicalPath={PhysicalPath} OriginalFileName={OriginalFileName}", id, path, document.OriginalFileName);
        return PhysicalFile(path, "application/pdf", document.OriginalFileName, enableRangeProcessing: true);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await _documents.DeleteAsync(id, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    private static DocumentDto ToDto(DocumentMetadata document) => new(
        document.Id,
        document.OriginalFileName,
        document.FileSize,
        document.UploadedAt,
        document.PageCount,
        document.ChunkCount,
        document.Status.ToString(),
        document.Error);
}
