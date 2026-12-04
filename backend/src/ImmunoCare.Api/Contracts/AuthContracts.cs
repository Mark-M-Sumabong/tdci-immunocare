using System.ComponentModel.DataAnnotations;
using ImmunoCare.Application.Authentication;

namespace ImmunoCare.Api.Contracts;

public sealed record LoginRequest(
    [Required, MaxLength(254)] string Email,
    [Required, MaxLength(PasswordPolicy.MaximumLength)] string Password);

/// <summary>The signed-in user, for the top bar.</summary>
public sealed record CurrentUserResponse(int UserId, string Email, string DisplayName, int ClientId, string ClientName);
