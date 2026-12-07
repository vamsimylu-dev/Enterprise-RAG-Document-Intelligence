using System.Security.Cryptography;
using System.Text;
using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.Data;
using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LargeDocumentRAG.Api.Services;

public sealed record AuthSession(
    AuthUserEntity User,
    string AccessToken,
    int ExpiresInSeconds,
    string RefreshToken,
    Guid RefreshTokenFamilyId);

public sealed class AuthService(
    RagDbContext db,
    IPasswordHasher<AuthUserEntity> passwordHasher,
    JwtTokenService jwtTokenService,
    IOptions<AuthenticationOptions> authenticationOptions,
    IOptions<DatabaseOptions> databaseOptions)
{
    private const int MinimumPasswordLength = 12;

    public async Task<AuthSession?> LoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        string normalizedEmail = NormalizeEmail(email);
        AuthUserEntity? user = await db.AuthUsers.SingleOrDefaultAsync(item => item.NormalizedEmail == normalizedEmail, cancellationToken);
        if (user is null)
            return null;

        PasswordVerificationResult result = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed)
            return null;
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = passwordHasher.HashPassword(user, password);

        return await CreateSessionAsync(user, cancellationToken);
    }

    public async Task<AuthSession?> BootstrapAsync(
        string email,
        string password,
        string? providedBootstrapKey,
        CancellationToken cancellationToken)
    {
        AuthenticationOptions auth = authenticationOptions.Value;
        Guid? configuredTenantId = databaseOptions.Value.LegacyTenantId;
        if (string.IsNullOrWhiteSpace(auth.BootstrapKey) ||
            Encoding.UTF8.GetByteCount(auth.BootstrapKey) < 32 ||
            !FixedTimeEquals(auth.BootstrapKey, providedBootstrapKey) ||
            !IsStrongPassword(password) ||
            await db.AuthUsers.AnyAsync(cancellationToken))
            return null;

        Guid tenantId;
        if (configuredTenantId is Guid existingTenantId && existingTenantId != Guid.Empty)
        {
            tenantId = existingTenantId;
        }
        else
        {
            bool tenantDataExists =
                await db.KnowledgeBases.AnyAsync(cancellationToken) ||
                await db.Documents.AnyAsync(cancellationToken) ||
                await db.DocumentChunks.AnyAsync(cancellationToken) ||
                await db.IndexingJobs.AnyAsync(cancellationToken);
            if (tenantDataExists)
                return null;

            tenantId = Guid.NewGuid();
        }

        AuthUserEntity user = new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = email.Trim(),
            NormalizedEmail = NormalizeEmail(email),
            IsTenantAdmin = true,
            IsBootstrapAccount = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password);
        db.AuthUsers.Add(user);
        return await CreateSessionAsync(user, cancellationToken);
    }

    public async Task<InvitationResponse?> CreateInvitationAsync(
        string email,
        Guid tenantId,
        Guid createdByUserId,
        CancellationToken cancellationToken)
    {
        string normalizedEmail = NormalizeEmail(email);
        if (await db.AuthUsers.AnyAsync(item => item.NormalizedEmail == normalizedEmail, cancellationToken))
            return null;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        string token = CreateOpaqueToken();
        AuthInvitationEntity invitation = new()
        {
            TokenHash = HashToken(token),
            TenantId = tenantId,
            Email = email.Trim(),
            NormalizedEmail = normalizedEmail,
            CreatedByUserId = createdByUserId,
            CreatedAt = now,
            ExpiresAt = now.AddHours(24)
        };
        db.AuthInvitations.Add(invitation);
        await db.SaveChangesAsync(cancellationToken);
        return new InvitationResponse(invitation.Email, token, invitation.ExpiresAt);
    }

    public async Task<bool> AcceptInvitationAsync(
        string token,
        string password,
        CancellationToken cancellationToken)
    {
        if (!IsStrongPassword(password))
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        string tokenHash = HashToken(token);
        AuthInvitationEntity? invitation = await db.AuthInvitations
            .FromSqlInterpolated($"SELECT * FROM auth_invitations WHERE \"TokenHash\" = {tokenHash} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (invitation is null ||
            invitation.AcceptedAt is not null ||
            invitation.ExpiresAt <= DateTimeOffset.UtcNow ||
            await db.AuthUsers.AnyAsync(item => item.NormalizedEmail == invitation.NormalizedEmail, cancellationToken))
            return false;

        AuthUserEntity user = new()
        {
            Id = Guid.NewGuid(),
            TenantId = invitation.TenantId,
            Email = invitation.Email,
            NormalizedEmail = invitation.NormalizedEmail,
            IsTenantAdmin = false,
            CreatedAt = DateTimeOffset.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password);
        invitation.AcceptedAt = DateTimeOffset.UtcNow;
        db.AuthUsers.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<AuthSession?> RefreshAsync(string? rawToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        string tokenHash = HashToken(rawToken);
        RefreshTokenEntity? storedToken = await db.RefreshTokens
            .FromSqlInterpolated($"SELECT * FROM refresh_tokens WHERE \"TokenHash\" = {tokenHash} FOR UPDATE")
            .Include(item => item.User)
            .SingleOrDefaultAsync(cancellationToken);
        if (storedToken is null)
            return null;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (storedToken.RevokedAt is not null)
        {
            await db.RefreshTokens
                .Where(item => item.FamilyId == storedToken.FamilyId && item.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.RevokedAt, now), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        if (storedToken.ExpiresAt <= now)
        {
            storedToken.RevokedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        AuthSession next = CreateSessionValue(storedToken.User, storedToken.FamilyId);
        storedToken.RevokedAt = now;
        storedToken.ReplacedByTokenHash = HashToken(next.RefreshToken);
        db.RefreshTokens.Add(CreateRefreshToken(next.User.Id, storedToken.FamilyId, next.RefreshToken, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return next;
    }

    public async Task RevokeRefreshTokenAsync(string? rawToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return;

        string tokenHash = HashToken(rawToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        RefreshTokenEntity? storedToken = await db.RefreshTokens
            .FromSqlInterpolated($"SELECT * FROM refresh_tokens WHERE \"TokenHash\" = {tokenHash} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (storedToken is null)
            return;

        await db.RefreshTokens
            .Where(item => item.FamilyId == storedToken.FamilyId && item.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.RevokedAt, DateTimeOffset.UtcNow), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public static bool IsStrongPassword(string password) =>
        password.Length >= MinimumPasswordLength &&
        password.Any(char.IsLower) &&
        password.Any(char.IsUpper) &&
        password.Any(char.IsDigit) &&
        password.Any(character => !char.IsLetterOrDigit(character));

    private async Task<AuthSession> CreateSessionAsync(AuthUserEntity user, CancellationToken cancellationToken)
    {
        AuthSession session = CreateSessionValue(user, Guid.NewGuid());
        db.RefreshTokens.Add(CreateRefreshToken(user.Id, session.RefreshTokenFamilyId, session.RefreshToken, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        return session;
    }

    private AuthSession CreateSessionValue(AuthUserEntity user, Guid familyId)
    {
        (string accessToken, int expiresInSeconds) = jwtTokenService.CreateAccessToken(user);
        return new AuthSession(user, accessToken, expiresInSeconds, CreateOpaqueToken(), familyId);
    }

    private RefreshTokenEntity CreateRefreshToken(Guid userId, Guid familyId, string rawToken, DateTimeOffset now) =>
        new()
        {
            TokenHash = HashToken(rawToken),
            FamilyId = familyId,
            UserId = userId,
            CreatedAt = now,
            ExpiresAt = now.AddDays(authenticationOptions.Value.RefreshTokenDays)
        };

    private static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();

    private static string CreateOpaqueToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool FixedTimeEquals(string expected, string? provided)
    {
        if (provided is null)
            return false;
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
        byte[] providedBytes = Encoding.UTF8.GetBytes(provided);
        return expectedBytes.Length == providedBytes.Length &&
            CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }
}
