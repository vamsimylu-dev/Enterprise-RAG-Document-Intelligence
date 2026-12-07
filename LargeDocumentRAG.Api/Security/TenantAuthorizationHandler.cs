using Microsoft.AspNetCore.Authorization;

namespace LargeDocumentRAG.Api.Security;

public sealed class TenantAuthorizationHandler : AuthorizationHandler<TenantRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, TenantRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            Guid.TryParse(context.User.FindFirst("tenant_id")?.Value, out Guid tenantId) &&
            tenantId != Guid.Empty)
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public sealed class TenantRequirement : IAuthorizationRequirement;