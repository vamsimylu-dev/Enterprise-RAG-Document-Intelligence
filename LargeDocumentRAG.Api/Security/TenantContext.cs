using System.Security.Claims;

namespace LargeDocumentRAG.Api.Security;

public interface ITenantContext
{
    Guid TenantId { get; }
}

public sealed class TenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext
{
    public Guid TenantId
    {
        get
        {
            string? value = httpContextAccessor.HttpContext?.User.FindFirstValue("tenant_id");
            if (!Guid.TryParse(value, out Guid tenantId) || tenantId == Guid.Empty)
                throw new UnauthorizedAccessException("The authenticated user does not have a valid tenant_id claim.");
            return tenantId;
        }
    }
}