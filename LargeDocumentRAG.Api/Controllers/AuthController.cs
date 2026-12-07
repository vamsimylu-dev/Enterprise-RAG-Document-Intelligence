using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.DTOs;
using LargeDocumentRAG.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;

namespace LargeDocumentRAG.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    AuthService authService,
    IOptions<AuthenticationOptions> authenticationOptions,
    IWebHostEnvironment environment,
    ILogger<AuthController> logger) : ControllerBase
{
    private const string RefreshCookieName = "document-assistant-refresh";

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        AuthSession? session = await authService.LoginAsync(request.Email, request.Password, cancellationToken);
        if (session is null)
            return Unauthorized(new { message = "Email or password is incorrect." });

        SetRefreshCookie(session.RefreshToken);
        return Ok(ToResponse(session));
    }

    [AllowAnonymous]
    [HttpPost("bootstrap")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Bootstrap(
        BootstrapRequest request,
        [FromHeader(Name = "X-Bootstrap-Key")] string? bootstrapKey,
        CancellationToken cancellationToken)
    {
        if (!AuthService.IsStrongPassword(request.Password))
            return BadRequest(new { message = "Password must be at least 12 characters and include upper/lowercase letters, a number, and a symbol." });

        try
        {
            AuthSession? session = await authService.BootstrapAsync(request.Email, request.Password, bootstrapKey, cancellationToken);
            if (session is null)
                return Unauthorized(new { message = "Bootstrap is unavailable or the supplied credentials are invalid." });

            SetRefreshCookie(session.RefreshToken);
            return Ok(ToResponse(session));
        }
        catch (DbUpdateException exception)
        {
            logger.LogWarning(exception, "Concurrent or duplicate initial administrator bootstrap was rejected.");
            return Conflict(new { message = "Bootstrap is already complete or the email is already registered." });
        }
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken cancellationToken)
    {
        if (Request.Headers["X-Refresh-Request"] != "1")
            return BadRequest(new { message = "The refresh request header is required." });

        AuthSession? session = await authService.RefreshAsync(Request.Cookies[RefreshCookieName], cancellationToken);
        if (session is null)
        {
            ClearRefreshCookie();
            return Unauthorized();
        }

        SetRefreshCookie(session.RefreshToken);
        return Ok(ToResponse(session));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await authService.RevokeRefreshTokenAsync(Request.Cookies[RefreshCookieName], cancellationToken);
        ClearRefreshCookie();
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("invitations/accept")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> AcceptInvitation(AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        if (!AuthService.IsStrongPassword(request.Password))
            return BadRequest(new { message = "Password must be at least 12 characters and include upper/lowercase letters, a number, and a symbol." });

        try
        {
            bool accepted = await authService.AcceptInvitationAsync(request.Token, request.Password, cancellationToken);
            return accepted ? NoContent() : BadRequest(new { message = "The invitation is invalid, expired, or already used." });
        }
        catch (DbUpdateException exception)
        {
            logger.LogWarning(exception, "Invitation acceptance conflicted with an existing user account.");
            return Conflict(new { message = "An account with this email is already registered." });
        }
    }

    private void SetRefreshCookie(string token)
    {
        SameSiteMode sameSite = Enum.Parse<SameSiteMode>(authenticationOptions.Value.RefreshTokenSameSite, true);
        Response.Cookies.Append(RefreshCookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = !environment.IsDevelopment() || sameSite == SameSiteMode.None,
            SameSite = sameSite,
            Path = "/api/auth",
            Expires = DateTimeOffset.UtcNow.AddDays(authenticationOptions.Value.RefreshTokenDays)
        });
    }

    private void ClearRefreshCookie()
    {
        SameSiteMode sameSite = Enum.Parse<SameSiteMode>(authenticationOptions.Value.RefreshTokenSameSite, true);
        Response.Cookies.Delete(RefreshCookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = !environment.IsDevelopment() || sameSite == SameSiteMode.None,
            SameSite = sameSite,
            Path = "/api/auth"
        });
    }

    private static AuthResponse ToResponse(AuthSession session) =>
        new(session.AccessToken, session.ExpiresInSeconds, session.User.Email);
}
