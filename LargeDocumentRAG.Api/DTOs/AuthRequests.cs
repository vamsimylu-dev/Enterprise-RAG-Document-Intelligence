
using System.ComponentModel.DataAnnotations;

namespace LargeDocumentRAG.Api.DTOs;

public sealed record LoginRequest(
    [Required, EmailAddress, StringLength(320)] string Email,
    [Required, StringLength(256, MinimumLength = 1)] string Password);

public sealed record BootstrapRequest(
    [Required, EmailAddress, StringLength(320)] string Email,
    [Required, StringLength(256, MinimumLength = 12)] string Password);

public sealed record CreateInvitationRequest(
    [Required, EmailAddress, StringLength(320)] string Email);

public sealed record AcceptInvitationRequest(
    [Required, StringLength(128, MinimumLength = 32)] string Token,
    [Required, StringLength(256, MinimumLength = 12)] string Password);

public sealed record AuthResponse(
    string AccessToken,
    int ExpiresInSeconds,
    string Email);

public sealed record InvitationResponse(
    string Email,
    string Token,
    DateTimeOffset ExpiresAt);
