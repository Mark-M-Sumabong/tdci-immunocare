using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// F2: a change refused because the request is closed (Completed, Rejected or Cancelled) is written to the access log
/// as <c>medical-request.closed-change-refused</c>, after the transaction, with ids and the command only.
/// </summary>
internal static class ClosedRequestRefusals
{
    /// <summary>The access log entry when <paramref name="code"/> is <c>request-closed</c>; otherwise null.</summary>
    public static AccessEntry? EntryFor(int requestId, string command, string? code) =>
        code == ClosedRequests.Code
            ? new AccessEntry(AccessEvents.ClosedChangeRefused, Detail: ClosedRequests.Refusal(requestId, command))
            : null;
}
