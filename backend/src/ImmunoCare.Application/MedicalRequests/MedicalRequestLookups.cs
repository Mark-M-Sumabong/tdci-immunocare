using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Domain.Deployments;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>A crew member in the Crew / Employee search.</summary>
public sealed record CrewOption(int Id, string EmployeeNumber, string FamilyName, string GivenName, string Position, string DisplayName);

/// <summary>One page of crew search results. <see cref="HasMore"/> replaces a separate count query.</summary>
public sealed record CrewPage(IReadOnlyList<CrewOption> Items, int Page, int PageSize, bool HasMore);

/// <summary>A purpose or requesting unit.</summary>
public sealed record LookupOption(int Id, string Code, string Name);

public sealed record DeploymentOption(
    int Id,
    string VesselName,
    string Position,
    DateOnly JoiningDate,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeploymentStatus>))] DeploymentStatus Status,
    string Label);

/// <summary>A validated crew search.</summary>
public sealed record CrewSearch(string? Text, int Page, int PageSize)
{
    public const int MaxTextLength = 100;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Checks the query parameters; returns the search when they are valid, else null.</summary>
    public static CrewSearch? Create(string? search, int? page, int? pageSize, FieldErrors errors)
    {
        var text = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (text?.Length > MaxTextLength)
        {
            errors.Add(MedicalRequestFields.Search, MedicalRequestDraftValidator.TooLong(MaxTextLength));
        }

        if (page is < 1)
        {
            errors.Add(MedicalRequestFields.Page, "The page must be 1 or more.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {MaxPageSize}.");
        }

        return errors.IsEmpty ? new CrewSearch(text, page ?? 1, pageSize ?? DefaultPageSize) : null;
    }
}

/// <summary>
/// The choices Step 1 offers, all within the current client: active crew, active purposes and units, and a crew
/// member's current deployments. Implemented in Infrastructure (Module 2).
/// </summary>
public interface IMedicalRequestLookups
{
    /// <summary>Active crew whose family name, given name or employee number contains the text (case ignored; % and _ are literal).</summary>
    Task<CrewPage> SearchCrewAsync(CrewSearch search, CancellationToken cancellationToken);

    Task<IReadOnlyList<LookupOption>> ListPurposesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<LookupOption>> ListRequestingUnitsAsync(CancellationToken cancellationToken);

    /// <summary>The crew member's Planned and Onboard deployments, soonest first; empty for unknown or inactive crew.</summary>
    Task<IReadOnlyList<DeploymentOption>> ListDeploymentsAsync(int crewMemberId, CancellationToken cancellationToken);
}

/// <summary>How crew members and deployments are named on screen (English; the frontend may format its own).</summary>
public static class MedicalRequestDisplay
{
    /// <summary>"Santos, Jhiron (Crew ID: CRW-01458)". ImmunoCare keeps no middle name.</summary>
    public static string CrewMember(string familyName, string givenName, string employeeNumber) =>
        $"{familyName.Trim()}, {givenName.Trim()} (Crew ID: {employeeNumber.Trim()})";

    /// <summary>"MV Ocean Star / Joining – Mar 15, 2026", or "… / Onboard since …" once joined.</summary>
    public static string Deployment(string vesselName, DeploymentStatus status, DateOnly joiningDate)
    {
        var when = status switch
        {
            DeploymentStatus.Planned => "Joining",
            DeploymentStatus.Onboard => "Onboard since",
            DeploymentStatus.Completed => "Signed off, joined",
            DeploymentStatus.Cancelled => "Cancelled, was joining",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
        };
        return $"{vesselName.Trim()} / {when} – {joiningDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
    }
}
