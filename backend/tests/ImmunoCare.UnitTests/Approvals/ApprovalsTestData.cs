using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>Shared data of the Approvals queue's tests. "Now" is Tuesday 29 December 2026, 10:00 in Manila; 31 December and 1 January are holidays.</summary>
internal static class ApprovalsTestData
{
    public const int ApproverId = 9;
    public const int Requester = 7;

    public static readonly WorkingCalendar Calendar =
        new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), [new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 1)]);

    public static readonly DateTimeOffset Now = At(12, 29, 10);

    public static readonly RequestScopeViewer MayApprove = new(ApproverId, CanApprove: true, CanViewTeam: false, CanViewAll: true, []);

    public static readonly RequestScopeViewer MayNot = MayApprove with { CanApprove = false };

    public static DateTimeOffset At(int month, int day, int hour, int minute = 0) =>
        new(month == 1 ? 2027 : 2026, month, day, hour, minute, 0, TimeSpan.FromHours(8));

    public static PendingRequestFact Request(
        int id,
        MedicalRequestPriority priority = MedicalRequestPriority.Standard,
        DateTimeOffset? at = null,
        int? submitter = Requester,
        MedicalRequestStage stage = MedicalRequestStage.PendingApproval,
        params PausedInterval[] paused) =>
        new(id, stage, priority, submitter, at ?? At(12, 28, 15), null, paused);

    public static ApprovalRequestRow Row(int id, MedicalRequestStage stage = MedicalRequestStage.PendingApproval, int? submitter = Requester) => new(
        id, $"IMC-REQ-{id}", 5, stage, MedicalRequestPriority.Standard, 400 + id, "Aquino, Alvin", $"CRW-{id}", new NamedReference(1, "PEME"),
        new NamedReference(2, "Crewing Operations"), "MV Ocean Star", null, new DateOnly(2027, 1, 15), submitter, "Test Requester", At(12, 28, 15), null, [], null,
        null, false, RequestAccess.Act);

    /// <summary>A change step waiting for the approver's role, as the engine holds it.</summary>
    public static ApprovalQueueFact Change(int instanceId, int requestId, DateTimeOffset at, int submitter = Requester, string role = SystemRoles.HrManager)
    {
        var change = new ChangeRequest
        {
            Id = 1000 + instanceId,
            ClientId = 1,
            MedicalRequestId = requestId,
            Kind = ChangeRequestKind.Reschedule,
            Status = ChangeRequestStatus.PendingApproval,
            SubmittedBy = submitter,
            SubmittedAt = at,
            Payload = "{}",
        };
        var instance = ApprovalInstance.Start(
            1, requestId, change.Id, 1, [new ApprovalStepSpec(1, ApproverKind.Role, role, null, ApprovalStepMode.AnyOne, ApprovalStepKind.Approve, 8)], at);
        instance.Id = instanceId;
        return new ApprovalQueueFact(instance, change, new ApprovalQueueSubject($"IMC-REQ-{requestId}", 400 + requestId, "Aquino, Alvin", "Test Requester", null));
    }

    public sealed class Calendars : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Calendar);
    }

    public sealed class Client : ICurrentClient
    {
        public int? ClientId => 1;
    }

    public sealed class User(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    public sealed class Granted(params string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }

    public sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
