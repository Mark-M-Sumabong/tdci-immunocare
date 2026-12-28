using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

/// <summary>An edit's database work (Infrastructure), for the session's client and in the change request's unit of work.</summary>
public interface IRequestEditStore
{
    /// <summary>The request as it stands; who may see it is the caller's check. Null when it isn't the client's.</summary>
    Task<EditableRequest?> FindAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>What the ids point to; names are given even for a unit or vessel no longer available.</summary>
    Task<EditReferences> ReferencesAsync(int requestId, int? requestingUnitId, int? deploymentId, CancellationToken cancellationToken);

    /// <summary>The request's current estimate with its items, for the preview; null without one.</summary>
    Task<MedicalRequestCostEstimate?> EstimateAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.ApplyEdit"/> to the request, with a new estimate snapshot when the coverage
    /// changed and the <see cref="MedicalRequestEditedEvent"/>. The caller's commit saves it.
    /// </summary>
    Task ApplyAsync(int requestId, int changeRequestId, RequestEdit edit, CancellationToken cancellationToken);
}

/// <summary>
/// The Edit kind (decisions 5 and 6). An edit of minor fields only is applied when it is submitted; one with a material
/// field waits, whole, for approval. The rules run again when it is applied, on the request as it then stands.
/// </summary>
public sealed class EditChangeHandler(IRequestEditStore store, IChangeRequestReadStore reads) : IChangeRequestKindHandler
{
    public ChangeRequestKind Kind => ChangeRequestKind.Edit;

    public ApprovalActionType? ActionType => ApprovalActionType.Edit;

    public int PayloadVersion => 1;

    public ChangeRequestAccess AccessFor(ChangeRequestTarget target) => EditAccess.For(target);

    public bool AllowsStage(MedicalRequestStage stage) => MedicalRequest.CanEdit(stage);

    public async Task<CheckedPayload?> CheckAsync(ChangeRequestDraft draft, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (EditChange.Parse(draft.Payload, errors) is not { } change
            || await store.FindAsync(draft.Target.RequestId, cancellationToken) is not { } request)
        {
            return null;
        }

        if (!draft.ForSubmit)
        {
            // A draft may be incomplete or out of date, but never holds a value that can't be read or a locked field.
            foreach (var field in change.Fields)
            {
                if (EditMatrix.Of(field, request.Stage).Lock is { } why)
                {
                    errors.Add(field, EditMessages.Of(why));
                }
                else if (change.Problems.TryGetValue(field, out var problem))
                {
                    errors.Add(field, problem);
                }
            }

            return errors.IsEmpty ? new CheckedPayload(change.ToJson(), new ApprovalFacts()) : null;
        }

        var edit = EditRules.Evaluate(request, change, await store.ReferencesAsync(request.Id, change.RequestingUnitId, change.DeploymentId, cancellationToken));
        foreach (var (field, problem) in edit.Problems)
        {
            errors.Add(field, problem);
        }

        if (errors.IsEmpty && edit.Changed.Count == 0)
        {
            errors.Add(ChangeRequestFields.Payload, EditMessages.NothingToChange);
        }

        if (draft.ReasonCode is { } code
            && (await reads.ReasonsAsync(ChangeReasonSet.Edit, cancellationToken)).All(r => !string.Equals(r.Code, code, StringComparison.Ordinal)))
        {
            errors.Add(ChangeRequestFields.ReasonCode, EditMessages.ReasonUnavailable);
        }

        if (draft.ReasonText is null && (edit.Material || draft.ReasonCode == ChangeReason.OtherCode))
        {
            errors.Add(ChangeRequestFields.ReasonText, EditMessages.JustificationRequired);
        }

        return errors.IsEmpty
            ? new CheckedPayload(edit.ToStore().ToJson(), new ApprovalFacts(MaterialChange: edit.Material), NeedsApproval: edit.Material)
            : null;
    }

    public async Task<ApplyResult> ApplyAsync(
        IChangeRequestSession session, ChangeRequest changeRequest, ChangeRequestTarget target, int by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var change = Stored(changeRequest.Payload);
        if (!AllowsStage(target.Stage) || await store.FindAsync(target.RequestId, cancellationToken) is not { } request)
        {
            return ApplyResult.Refused(ChangeRequestCodes.CannotApply);
        }

        var edit = EditRules.Evaluate(request, change, await store.ReferencesAsync(request.Id, change.RequestingUnitId, change.DeploymentId, cancellationToken));
        if (edit.Problems.Count > 0)
        {
            return ApplyResult.Refused(ChangeRequestCodes.CannotApply);
        }

        var after = edit.After;
        await store.ApplyAsync(
            request.Id,
            changeRequest.Id,
            new RequestEdit(
                by, at, after.Priority!.Value, after.RequestingUnitId!.Value, after.DeploymentId, after.Remarks,
                after.CoverageType, after.CompanySharePercent, edit.OverriddenFromPolicy, Guid.NewGuid()),
            cancellationToken);
        return ApplyResult.Applied((request.Values with { Fields = change.Fields }).ToJson());
    }

    /// <summary>
    /// The change with names, for its author and approvers. Before is the request's present value until it is applied,
    /// then the value replaced; a rejected or withdrawn one never replaced anything, so it has none.
    /// </summary>
    public async Task<IReadOnlyList<ChangeRequestFieldView>> DescribeAsync(ChangeRequest changeRequest, CancellationToken cancellationToken)
    {
        var change = Stored(changeRequest.Payload);
        var before = changeRequest switch
        {
            { Before: { } replaced } => Stored(replaced),
            { Status: ChangeRequestStatus.Draft or ChangeRequestStatus.PendingApproval } =>
                (await store.FindAsync(changeRequest.MedicalRequestId, cancellationToken))?.Values,
            _ => null,
        };
        var newNames = await store.ReferencesAsync(changeRequest.MedicalRequestId, change.RequestingUnitId, change.DeploymentId, cancellationToken);
        var oldNames = before is null
            ? null
            : await store.ReferencesAsync(changeRequest.MedicalRequestId, before.RequestingUnitId, before.DeploymentId, cancellationToken);
        return
        [
            .. change.Fields.Select(field => new ChangeRequestFieldView(
                field,
                before is null ? null : EditPreviewBuilder.Value(before, field, oldNames!),
                EditPreviewBuilder.Value(change, field, newNames))),
        ];
    }

    internal static EditChange Stored(string json)
    {
        using var document = JsonDocument.Parse(json);
        return EditChange.Parse(document.RootElement, new FieldErrors()) ?? throw new InvalidOperationException("A stored edit can't be read.");
    }
}

/// <summary>
/// Who may edit: before approval, Part 1's rule (the person who created it, with <c>medical-requests.create</c>); after
/// it, anyone who can open the request with <c>medical-requests.edit</c>.
/// </summary>
public static class EditAccess
{
    public static ChangeRequestAccess For(ChangeRequestTarget target) =>
        target.Stage == MedicalRequestStage.PendingApproval
            ? new ChangeRequestAccess(Permissions.MedicalRequestsCreate, CreatorOnly: true)
            : new ChangeRequestAccess(Permissions.MedicalRequestsEdit);
}

/// <summary>POST .../{id}/edit/preview: the same payload as the change request; left out or empty, it only describes the form.</summary>
public sealed record EditPreviewInput(JsonElement? Payload);

/// <param name="Value">The value as text: an id, an enum name, a number, a date (<c>yyyy-MM-dd</c>) or a time; null when empty.</param>
/// <param name="Label">The name an id stands for.</param>
public sealed record EditValueView(string? Value, string? Label = null);

/// <param name="Lock">Why it is read-only, when <paramref name="Rule"/> is Locked.</param>
/// <param name="After">Null when it doesn't change.</param>
/// <param name="Problem">Why the value sent is refused.</param>
public sealed record EditFieldView(string Field, EditRule Rule, EditLock? Lock, EditValueView Before, EditValueView? After, string? Problem);

/// <param name="Basis"><c>requested</c>: the date asked for, until approval; <c>sla</c>: the SLA due date, from then on.</param>
public sealed record EditTargetView(DateOnly Date, string Basis);

public sealed record EditCoverageSide(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CoverageType>))] CoverageType? CoverageType, int? CompanySharePercent, bool DiffersFromPolicy);

public sealed record EditCoverageView(EditCoverageSide Before, EditCoverageSide After);

public sealed record EditSplitView(MoneyView Company, MoneyView Crew, string CompanyPercent, CoverageStatus Status);

/// <param name="Incomplete">Some components have no price, so the total is too low.</param>
public sealed record EditEstimateView(MoneyView Total, EditSplitView Before, EditSplitView After, bool Incomplete);

/// <param name="Version">The request's version, to send as <c>requestVersion</c>.</param>
/// <param name="NeedsApproval">The edit as sent has a material change and would wait for approval.</param>
/// <param name="ChangePending">Another change waits for approval, so nothing can be submitted now.</param>
/// <param name="Estimate">Only with <c>medical-requests.view-cost</c>, and only when there is one.</param>
public sealed record EditPreviewView(
    int RequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version,
    IReadOnlyList<EditFieldView> Fields,
    bool HasChanges,
    bool NeedsApproval,
    bool ChangePending,
    EditTargetView TargetCompletion,
    EditCoverageView Coverage,
    EditEstimateView? Estimate);

public static class EditPreviewBuilder
{
    public const string TargetRequested = "requested";
    public const string TargetSla = "sla";

    public static EditPreviewView Build(
        EditableRequest request,
        EditEvaluation edit,
        EditReferences present,
        EditReferences sent,
        MedicalRequestCostEstimate? estimate,
        WorkingCalendar calendar,
        DateTimeOffset now,
        bool changePending) =>
        new(
            request.Id,
            request.Stage,
            request.Version,
            [.. EditFields.All.Select(field =>
            {
                var cell = EditMatrix.Of(field, request.Stage);
                return new EditFieldView(
                    field,
                    cell.Rule,
                    cell.Lock,
                    EditFields.Editable.Contains(field) ? Value(request.Values, field, present) : ReadOnly(request, field),
                    edit.Changed.Contains(field) ? Value(edit.After, field, sent) : null,
                    edit.Problems.GetValueOrDefault(field));
            })],
            edit.Changed.Count > 0,
            edit.Material,
            changePending,
            Target(request, calendar, now),
            new EditCoverageView(Side(request, request.CoverageType, request.CompanySharePercent), Side(request, edit.After.CoverageType, edit.After.CompanySharePercent)),
            Estimate(estimate, edit.After));

    public static EditValueView Value(EditChange values, string field, EditReferences names) => new(
        values.Value(field),
        field switch
        {
            EditFields.RequestingUnitId => names.UnitName,
            EditFields.DeploymentId when values.DeploymentId is not null => names.VesselName,
            _ => null,
        });

    /// <summary>No editable field feeds it (decision 5): the date asked for, then the SLA due date once the clock runs.</summary>
    public static EditTargetView Target(EditableRequest request, WorkingCalendar calendar, DateTimeOffset now)
    {
        var sla = SlaCalculator.Calculate(
            new SlaFacts(request.Stage, request.ApprovedAt, request.RequestedAt, null, request.SlaTargetWorkingDays ?? SlaCalculator.DefaultTargetWorkingDays),
            calendar,
            now);
        return sla.DueDate is { } due ? new EditTargetView(due, TargetSla) : new EditTargetView(request.TargetCompletionDate, TargetRequested);
    }

    private static EditCoverageSide Side(EditableRequest request, CoverageType? type, int? share) =>
        new(type, share, ServiceCoverageValidator.IsOverridden(request.Policy, type, share));

    /// <summary>The estimate's own prices and limit, split as now and as edited: what applying it will store.</summary>
    private static EditEstimateView? Estimate(MedicalRequestCostEstimate? estimate, EditChange after)
    {
        if (estimate is null)
        {
            return null;
        }

        var prices = estimate.Items.OrderBy(i => i.Position).Select(i => i.Price).ToList();
        EditSplitView Split(CoverageType? type, int? share)
        {
            var split = CostSplitCalculator.Split(prices, type, share, estimate.LimitPerRequest);
            return new EditSplitView(
                MoneyView.Of(split.CompanyTotal, estimate.Currency), MoneyView.Of(split.CrewTotal, estimate.Currency), split.CompanyPercent, split.Status);
        }

        return new EditEstimateView(
            MoneyView.Of(estimate.Total, estimate.Currency),
            Split(estimate.CoverageType, estimate.CompanySharePercent),
            Split(after.CoverageType, after.CompanySharePercent),
            estimate.Incomplete);
    }

    private static EditValueView ReadOnly(EditableRequest r, string field) => field switch
    {
        EditFields.CrewMemberId => Of(r.CrewMember),
        EditFields.RequestType => new(r.RequestType.ToString()),
        EditFields.PurposeId => Of(r.Purpose),
        EditFields.PackageId => Of(r.Package),
        EditFields.TargetCompletionDate => new(Date(r.TargetCompletionDate)),
        EditFields.ClinicId => Of(r.Clinic),
        EditFields.AppointmentDate => new(r.AppointmentDate is { } date ? Date(date) : null),
        EditFields.AppointmentStartTime => new(r.AppointmentStartTime?.ToString("HH:mm", CultureInfo.InvariantCulture)),

        // The services and documents have their own tabs.
        _ => new(null),
    };

    private static EditValueView Of(NamedReference? reference) => new(reference?.Id.ToString(CultureInfo.InvariantCulture), reference?.Name);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>What the Edit form's lists offer now; the wizard's own lists need <c>medical-requests.create</c>, which an editor may not hold.</summary>
/// <param name="Deployments">The crew member's planned and current ones.</param>
public sealed record EditOptionsView(IReadOnlyList<LookupOption> RequestingUnits, IReadOnlyList<DeploymentOption> Deployments);

public interface IEditPreviews
{
    /// <summary>The form's lists, for whoever may edit the request now.</summary>
    Task<ChangeRequestResult<EditOptionsView>> OptionsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>What an edit would do. Saves nothing; refused as submitting it would be (who may, and the status).</summary>
    Task<ChangeRequestResult<EditPreviewView>> PreviewAsync(int requestId, EditPreviewInput input, CancellationToken cancellationToken);
}

public sealed class EditPreviewService(
    IRequestEditStore store,
    IChangeRequestReadStore reads,
    IWorkingCalendars calendars,
    IMedicalRequestLookups lookups,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IEditPreviews
{
    public async Task<ChangeRequestResult<EditOptionsView>> OptionsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await RefusalAsync<EditOptionsView>(requestId, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        return await store.FindAsync(requestId, cancellationToken) is { } request
            ? ChangeRequestResult<EditOptionsView>.Ok(new EditOptionsView(
                await lookups.ListRequestingUnitsAsync(cancellationToken),
                await lookups.ListDeploymentsAsync(request.CrewMember.Id, cancellationToken)))
            : ChangeRequestResult<EditOptionsView>.NotFound;
    }

    /// <summary>Why the user can't edit the request now, as submitting the edit would answer; null when they can.</summary>
    private async Task<ChangeRequestResult<T>?> RefusalAsync<T>(int requestId, CancellationToken cancellationToken)
        where T : class
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId
            || await reads.RequestAsync(requestId, userId, cancellationToken) is not { } target
            || target.Stage == MedicalRequestStage.Draft)
        {
            return ChangeRequestResult<T>.NotFound;
        }

        if (EditAccess.For(target).Refusal<T>(target, userId, permissions) is { } refusal)
        {
            return refusal;
        }

        return MedicalRequest.CanEdit(target.Stage)
            ? null
            : ChangeRequestResult<T>.Conflict(target.Closed ? ChangeRequestCodes.RequestClosed : ChangeRequestCodes.WrongStatus);
    }

    public async Task<ChangeRequestResult<EditPreviewView>> PreviewAsync(int requestId, EditPreviewInput input, CancellationToken cancellationToken)
    {
        if (await RefusalAsync<EditPreviewView>(requestId, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var errors = new FieldErrors();
        var change = input.Payload is null ? EditChange.None : EditChange.Parse(input.Payload, errors);
        if (change is null)
        {
            return ChangeRequestResult<EditPreviewView>.Invalid(errors);
        }

        if (await store.FindAsync(requestId, cancellationToken) is not { } request)
        {
            return ChangeRequestResult<EditPreviewView>.NotFound;
        }

        var present = await store.ReferencesAsync(requestId, request.RequestingUnitId, request.DeploymentId, cancellationToken);
        var sent = await store.ReferencesAsync(requestId, change.RequestingUnitId, change.DeploymentId, cancellationToken);
        var edit = EditRules.Evaluate(request, change, sent);
        var open = (await reads.ForRequestAsync(requestId, cancellationToken)).Select(c => (c.Kind, c.Status));
        return ChangeRequestResult<EditPreviewView>.Ok(EditPreviewBuilder.Build(
            request,
            edit,
            present,
            sent,
            permissions.Has(Permissions.MedicalRequestsViewCost) ? await store.EstimateAsync(requestId, cancellationToken) : null,
            await calendars.GetAsync(cancellationToken),
            clock.GetUtcNow(),
            ChangeRequestConflicts.Check(ChangeRequestKind.Edit, open) is not null));
    }
}
