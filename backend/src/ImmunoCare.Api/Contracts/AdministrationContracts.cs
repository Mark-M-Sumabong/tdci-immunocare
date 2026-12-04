using System.ComponentModel.DataAnnotations;

namespace ImmunoCare.Api.Contracts;

/// <summary>The user's complete new set of roles (replaces the current set).</summary>
public sealed record SetUserRolesRequest([Required, MaxLength(20)] int[] RoleIds);

public sealed record SetUserActiveRequest([Required] bool? IsActive);
