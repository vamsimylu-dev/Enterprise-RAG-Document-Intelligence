using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.Models;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LargeDocumentRAG.Api.Services;

public sealed class JwtTokenService
{
    private readonly AuthenticationOptions _options;
    private readonly SigningCredentials _credentials;

    public JwtTokenService(IOptions<AuthenticationOptions> options)
    {
        _options = options.Value;
        byte[] key = Convert.FromBase64String(_options.SigningKey);
        _credentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256);
    }

    public (string Token, int ExpiresInSeconds) CreateAccessToken(AuthUserEntity user)
    {
        DateTime now = DateTime.UtcNow;
        DateTime expires = now.AddMinutes(_options.AccessTokenMinutes);
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString("D")),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new("tenant_id", user.TenantId.ToString("D")),
            new("role", user.IsTenantAdmin ? "TenantAdmin" : "TenantMember"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        ];
        JwtSecurityToken token = new(
            _options.Issuer,
            _options.Audience,
            claims,
            now,
            expires,
            _credentials);
        return (new JwtSecurityTokenHandler().WriteToken(token), checked((int)(expires - now).TotalSeconds));
    }
}
