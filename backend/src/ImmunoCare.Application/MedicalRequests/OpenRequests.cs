using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>Another request still open for the same crew member and purpose, which the viewer may open.</summary>
/// <param name="RequestNumber">The final number, or the older one of requests that never got one.</param>
public sealed record OpenRequestReference(
    int Id,
    string RequestNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    string? ClinicName,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime);

/// <summary>
/// The duplicate warning (medical-request-draft.md, section 14.24): the requests past Draft that aren't completed,
/// rejected or cancelled, for one crew member and purpose, without the request itself. A warning, never a block.
/// </summary>
/// <param name="Requests">Newest first.</param>
/// <param name="Hidden">How many more there are that the viewer may not open: only their number is told.</param>
public sealed record OpenRequests(IReadOnlyList<OpenRequestReference> Requests, int Hidden)
{
    public static readonly OpenRequests None = new([], 0);

    [JsonIgnore]
    public bool Any => Requests.Count + Hidden > 0;
}
