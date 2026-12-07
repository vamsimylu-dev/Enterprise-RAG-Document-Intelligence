using System.Security.Claims;
using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Api.Security;
using LargeDocumentRAG.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LargeDocumentRAG.Api.Controllers;

[ApiController]
[Authorize(Policy = "TenantAccess")]
[Route("api/auth/invitations")]
public sealed class TenantInvitationsController(
    AuthService authService,
    ITenantContext tenantContext,
    ILogger<TenantInvitationsController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<InvitationResponse>> Create(
        CreateInvitationRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.IsInRole("TenantAdmin"))
            return Forbid();

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out Guid userId))
            return Unauthorized();

        try
        {
            InvitationResponse? invitation = await authService.CreateInvitationAsync(
                request.Email,
                tenantContext.TenantId,
                userId,
                cancellationToken);
            if (invitation is null)
                return Conflict(new { message = "An account with this email is already registered." });
            return Ok(invitation);
        }
        catch (DbUpdateException exception)
        {
            logger.LogWarning(exception, "A duplicate tenant invitation was rejected.");
            return Conflict(new { message = "An account or invitation with this email already exists." });
        }
    }
}
