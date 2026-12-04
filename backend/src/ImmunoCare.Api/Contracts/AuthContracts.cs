using System.ComponentModel.DataAnnotations;
using ImmunoCare.Application.Authentication;

namespace ImmunoCare.Api.Contracts;

public sealed record LoginRequest(
    [Required, MaxLength(254)] string Email,
    [Required, MaxLength(PasswordPolicy.MaximumLength)] string Password);

/// <summary>
/// The signed-in user, for the top bar and to decide which modules the menu shows.
/// <see cref="Permissions"/> are those in the current access token: exactly what the API allows right now.
/// </summary>
public sealed record CurrentUserResponse(
    int UserId,
    string Email,
    string DisplayName,
    int ClientId,
    string ClientName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);
