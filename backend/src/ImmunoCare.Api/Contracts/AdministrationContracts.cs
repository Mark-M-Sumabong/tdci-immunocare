using System.ComponentModel.DataAnnotations;

namespace ImmunoCare.Api.Contracts;

/// <summary>The user's complete new set of roles (replaces the current set).</summary>
public sealed record SetUserRolesRequest([Required, MaxLength(20)] int[] RoleIds);

public sealed record SetUserActiveRequest([Required] bool? IsActive);

/// <summary>The job title printed under the user's approvals; null or empty clears it.</summary>
public sealed record SetUserTitleRequest([MaxLength(100)] string? Title);

/// <summary>The user's complete new set of requesting units, their teams (replaces the current set).</summary>
public sealed record SetUserRequestingUnitsRequest([Required, MaxLength(50)] int[] RequestingUnitIds);
