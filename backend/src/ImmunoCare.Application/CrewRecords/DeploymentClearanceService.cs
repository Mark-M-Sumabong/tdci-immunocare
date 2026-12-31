using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>
/// Deployment clearances (crew-medical-records.md, E6). A clearance is prepared by one person, approved by the one medical
/// officer they chose, and only then issued with a number and a document. The crew member's readiness is checked again at
/// every step, and on every read after that. Every command is guarded by the clearance's state and version, so sending one
/// twice does it once.
/// </summary>
public sealed class DeploymentClearanceService(
    IDeploymentClearanceStore store,
    ICrewRecordStore records,
    IClearancePdfWriter writer,
    IFileStorage storage,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IDeploymentClearances
{
    public const int MaxDecided = 50;
    public const string EnterNumberAndCode = "Enter the number and the verification code from the document.";
    public const string ChooseReason = "Choose a reason.";
    public const string NoteRequired = "Say what the reason is.";
    public const string UnknownReplaced = "Only an issued clearance of this crew member can be replaced.";

    private static readonly string[] ToCreate = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsCreateClearance];
    private static readonly string[] ToDecide = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsApproveClearance];

    // ---- Prepare ----

    public async Task<DeploymentClearanceResult> ReadinessAsync(int crewId, CancellationToken cancellationToken)
    {
        if (Missing(ToCreate) is { } missing)
        {
            return missing;
        }

        if (await records.FindAsync(crewId, cancellationToken) is not { } row)
        {
            return DeploymentClearanceResult.NotFound;
        }

        var userId = currentUser.UserId!.Value;
        var today = await TodayAsync(cancellationToken);
        var form = await store.FormAsync(crewId, cancellationToken);
        var facts = FactsOf(row);
        return new DeploymentClearanceResult(RecordDraftOutcome.Done, crewId, ClinicalContent: form.Restrictions is not null, Readiness: new ClearanceReadinessView(
            CrewRecordRowView.Of(row, today),
            await ChecksAsync(crewId, facts, today, cancellationToken),
            form.Restrictions,
            today,
            form.MaxMonths,
            [.. ClearanceNames.Types.Keys],
            form.Deployments,
            await store.ApproversAsync(userId, cancellationToken),
            form.Open is not { } open ? null : new OpenClearanceView(
                open.Id, ClearanceNames.Of(open.Status), open.CreatedBy == userId, open.CreatedBy is { } by ? await store.UserNameAsync(by, cancellationToken) : null),
            [
                .. form.Recent.Select(c => new ClearanceListItem(
                    c.Id, c.Number, ClearanceNames.Of(c.Status), ValidityOf(c, facts, today), c.Vessel, c.ValidFrom, c.ValidUntil, c.IssuedAt)),
            ]));
    }

    public async Task<DeploymentClearanceResult> StartAsync(int crewId, ClearanceInput input, CancellationToken cancellationToken)
    {
        if (Missing(ToCreate) is { } missing)
        {
            return missing;
        }

        int id;
        await using (var session = await store.BeginAsync(cancellationToken))
        {
            if (!await session.LockCrewAsync(crewId, cancellationToken) || await records.FindAsync(crewId, cancellationToken) is not { } row)
            {
                return DeploymentClearanceResult.NotFound;
            }

            if (await session.OpenAsync(crewId, cancellationToken) is { } open)
            {
                return open.IsDraft && open.CreatedBy == currentUser.UserId
                    ? await GetAsync(open.Id, cancellationToken)
                    : Conflict(ClearanceCodes.Open, open);
            }

            var today = await TodayAsync(cancellationToken);
            var facts = FactsOf(row);
            if (!DeploymentClearanceRules.IsReady(facts, today))
            {
                return new DeploymentClearanceResult(RecordDraftOutcome.Conflict, crewId, Code: ClearanceCodes.NotReady);
            }

            var form = await store.FormAsync(crewId, cancellationToken);
            var clearance = new DeploymentClearance { ClientId = session.ClientId, CrewMemberId = crewId };
            var errors = new FieldErrors();
            if (input.ReplacesId is { } replaced)
            {
                if (await store.FindAsync(replaced, cancellationToken) is { Status: DeploymentClearanceStatus.Issued } earlier && earlier.CrewMemberId == crewId)
                {
                    clearance.ReplacesId = replaced;
                }
                else
                {
                    errors.Add(ClearanceFields.ReplacesId, UnknownReplaced);
                }
            }

            await ApplyAsync(session, clearance, input, row.Rank, facts, form.MaxMonths, today, errors, cancellationToken);
            if (!errors.IsEmpty)
            {
                return Invalid(errors, clearance);
            }

            session.Add(clearance);
            if (!await session.CommitAsync(cancellationToken))
            {
                return Conflict(ClearanceCodes.StaleVersion, clearance);
            }

            id = clearance.Id;
        }

        return await GetAsync(id, cancellationToken);
    }

    public Task<DeploymentClearanceResult> SaveAsync(int id, ClearanceInput input, CancellationToken cancellationToken) =>
        ChangeAsync(id, input.Version, ToCreate, cancellationToken, async (session, clearance, facts, today) =>
        {
            if (NotDraftOfMine(clearance) is { } refused)
            {
                return refused;
            }

            var errors = new FieldErrors();
            var known = await store.FactsAsync(clearance, cancellationToken);
            await ApplyAsync(session, clearance, input, known.Crew.Rank, facts, known.MaxMonths, today, errors, cancellationToken);
            return errors.IsEmpty ? null : Invalid(errors, clearance);
        });

    /// <summary>Takes over the whole form and checks what is filled in.</summary>
    private async Task ApplyAsync(
        IDeploymentClearanceSession session, DeploymentClearance clearance, ClearanceInput input, string rank, CrewRecordFacts facts, int maxMonths, DateOnly today,
        FieldErrors errors, CancellationToken cancellationToken)
    {
        clearance.DeploymentType = CrewRecordListQuery.Known(input.DeploymentType, ClearanceFields.DeploymentType, ClearanceNames.Types, errors) ?? DeploymentType.CrewChangeOnboarding;
        if (input.DeploymentId is { } deploymentId)
        {
            if (await session.DeploymentAsync(clearance.CrewMemberId, deploymentId, cancellationToken) is { } deployment)
            {
                (clearance.Vessel, clearance.Position, clearance.JoinDate) = (deployment.Vessel, deployment.Position, deployment.JoiningDate);
            }
            else
            {
                errors.Add(ClearanceFields.DeploymentId, DeploymentClearanceRules.UnknownDeployment);
            }
        }
        else
        {
            clearance.Vessel = RecordDraftRules.Text(input.Vessel, DeploymentClearance.VesselMaxLength, ClearanceFields.Vessel, errors);
            clearance.Position = rank;
            clearance.JoinDate = input.JoinDate;
        }

        clearance.DeploymentId = input.DeploymentId;
        clearance.EndDate = input.EndDate;
        clearance.ValidFrom = input.ValidFrom;
        clearance.ValidUntil = input.ValidUntil;
        clearance.Restrictions = DeploymentClearanceRules.HasRestrictions(facts)
            ? RecordDraftRules.Text(input.Restrictions, DeploymentClearance.RestrictionsMaxLength, ClearanceFields.Restrictions, errors)
            : null;
        clearance.ApproverId = input.ApproverId;
        if (input.ApproverId is { } approver && (await store.ApproversAsync(currentUser.UserId!.Value, cancellationToken)).All(a => a.Id != approver))
        {
            errors.Add(ClearanceFields.ApproverId, DeploymentClearanceRules.UnknownApprover);
        }

        DeploymentClearanceRules.CheckDates(clearance, facts, maxMonths, today, errors);
    }

    public Task<DeploymentClearanceResult> SubmitAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken) =>
        ChangeAsync(id, input.Version, ToCreate, cancellationToken, async (session, clearance, facts, today) =>
        {
            if (NotDraftOfMine(clearance) is { } refused)
            {
                return refused;
            }

            if (!DeploymentClearanceRules.IsReady(facts, today))
            {
                return Conflict(ClearanceCodes.NotReady, clearance);
            }

            var withRestrictions = DeploymentClearanceRules.HasRestrictions(facts);
            var maxMonths = (await store.FactsAsync(clearance, cancellationToken)).MaxMonths;
            var errors = new FieldErrors();
            if (clearance.ValidFrom is { } from && clearance.ValidUntil > DeploymentClearanceRules.LatestValidUntil(facts, from, maxMonths))
            {
                return Conflict(ClearanceCodes.ValidUntilTooLate, clearance);
            }

            DeploymentClearanceRules.CheckDates(clearance, facts, maxMonths, today, errors);
            DeploymentClearanceRules.CheckComplete(clearance, withRestrictions, errors);
            if (!errors.IsEmpty)
            {
                return Invalid(errors, clearance);
            }

            var approverId = clearance.ApproverId!.Value;
            if (await OfficerAsync(clearance, cancellationToken) is null)
            {
                return Conflict(ClearanceCodes.ApproverNotAvailable, clearance);
            }

            if (ApprovalEngine.Resolve(await session.PoliciesAsync(cancellationToken), ApprovalActionType.DeploymentClearance, new ApprovalFacts()) is not { } policy
                || ApprovalEngine.CannotStart(policy) is not null)
            {
                return Conflict(ApprovalEngine.NoPolicy, clearance);
            }

            var now = clock.GetUtcNow();
            clearance.Submit(withRestrictions, now);
            session.Add(ApprovalInstance.StartForClearance(clearance.ClientId, id, policy.Id, approverId, policy.Steps.MinBy(s => s.Level)!.DueWorkingHours, now));
            session.Notify(NotificationKind.ClearanceSubmitted, id, [approverId]);
            return null;
        });

    /// <summary>
    /// By its author, before it is issued. Also by whoever may revoke clearances, because one that was left behind would
    /// keep the crew member from getting another.
    /// </summary>
    public Task<DeploymentClearanceResult> WithdrawAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken) =>
        ChangeAsync(id, input.Version, [Permissions.CrewRecordsView], cancellationToken, async (session, clearance, _, _) =>
        {
            var userId = currentUser.UserId!.Value;
            if (clearance.CreatedBy != userId && !permissions.Has(Permissions.CrewRecordsRevokeClearance))
            {
                return clearance.IsDraft ? NotAuthor(clearance) : Refused(ClearanceCodes.NotYours, clearance);
            }

            if (!clearance.IsOpen)
            {
                return Conflict(ClearanceCodes.Closed, clearance);
            }

            var now = clock.GetUtcNow();
            if (clearance.IsPending)
            {
                (await session.ApprovalAsync(id, cancellationToken))!.Withdraw(now);
            }

            clearance.Withdraw(userId, now);
            return null;
        });

    // ---- The officer's decision ----

    public Task<DeploymentClearanceResult> ApproveAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken) =>
        DecideAsync(id, ApprovalDecisionKind.Approved, input, cancellationToken);

    public Task<DeploymentClearanceResult> RejectAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken) =>
        DecideAsync(id, ApprovalDecisionKind.Rejected, input, cancellationToken);

    private Task<DeploymentClearanceResult> DecideAsync(int id, ApprovalDecisionKind decision, ClearanceDecisionInput input, CancellationToken cancellationToken) =>
        ChangeAsync(id, input.Version, ToDecide, cancellationToken, async (session, clearance, facts, today) =>
        {
            var userId = currentUser.UserId!.Value;
            if (clearance.IsDraft)
            {
                return NotAuthor(clearance);
            }

            if (clearance.CreatedBy == userId)
            {
                return Refused(ClearanceCodes.OwnRequest, clearance);
            }

            if (clearance.ApproverId != userId)
            {
                return Refused(ClearanceCodes.NotApprover, clearance);
            }

            if (!clearance.IsPending || await session.ApprovalAsync(id, cancellationToken) is not { } approval)
            {
                return Conflict(ClearanceCodes.Closed, clearance);
            }

            // The engine has the last word, as for every other approval.
            if (ApprovalEngine.Check(approval, approval.CurrentLevel, decision, new Approver(userId, new HashSet<string>()), clearance.CreatedBy) != DecisionCheck.Allowed)
            {
                return Refused(ClearanceCodes.NotApprover, clearance);
            }

            var errors = new FieldErrors();
            var note = RecordDraftRules.Text(input.Note, ApprovalStepDecision.NoteMaxLength, ClearanceFields.Note, errors);
            var reason = decision == ApprovalDecisionKind.Rejected ? MedicalRequestText.Normalize(input.ReasonCode) : null;
            if (decision == ApprovalDecisionKind.Rejected)
            {
                CheckReason(reason is not null && await session.IsRejectionReasonAsync(reason, cancellationToken), reason == ChangeReason.OtherCode, note, errors);
            }

            if (!errors.IsEmpty)
            {
                return Invalid(errors, clearance);
            }

            var now = clock.GetUtcNow();
            if (decision == ApprovalDecisionKind.Approved)
            {
                if (await CannotGoOnAsync(clearance, facts, today, cancellationToken) is { } stopped)
                {
                    return stopped;
                }

                if (await OfficerAsync(clearance, cancellationToken) is not { } officer)
                {
                    return Conflict(ClearanceCodes.ApproverNotAvailable, clearance);
                }

                clearance.Approve(userId, new ClearanceSignatory(officer.Name, officer.Title), now);
            }
            else
            {
                clearance.Reject(userId, now);
            }

            session.Add(new ApprovalStepDecision
            {
                ClientId = clearance.ClientId,
                InstanceId = approval.Id,
                Level = approval.CurrentLevel,
                Decision = decision,
                ReasonCode = reason,
                Note = note,
                DecidedBy = userId,
                DecidedAt = now,
            });
            approval.Record(decision, now);
            session.Notify(NotificationKind.ClearanceDecided, id, clearance.CreatedBy is { } author ? [author] : []);
            return null;
        });

    // ---- Issue, notify, revoke ----

    public async Task<DeploymentClearanceResult> IssueAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken)
    {
        string? stored = null;
        var issued = false;
        try
        {
            var result = await ChangeAsync(id, input.Version, [Permissions.CrewRecordsView], cancellationToken, async (session, clearance, facts, today) =>
            {
                if (clearance.IsDraft && clearance.CreatedBy != currentUser.UserId)
                {
                    return NotAuthor(clearance);
                }

                if (!MayIssue(clearance))
                {
                    return Refused(ClearanceCodes.NotYours, clearance);
                }

                if (clearance.Status is DeploymentClearanceStatus.Issued or DeploymentClearanceStatus.Revoked)
                {
                    return Conflict(ClearanceCodes.AlreadyIssued, clearance);
                }

                if (clearance.Status != DeploymentClearanceStatus.Approved)
                {
                    return Conflict(ClearanceCodes.NotApproved, clearance);
                }

                if (await CannotGoOnAsync(clearance, facts, today, cancellationToken) is { } stopped)
                {
                    return stopped;
                }

                var userId = currentUser.UserId!.Value;
                var now = clock.GetUtcNow();
                if (clearance.ReplacesId is { } replaced && await session.LockAsync(replaced, cancellationToken) is { Status: DeploymentClearanceStatus.Issued } earlier)
                {
                    earlier.Revoke(ClearanceRevocation.Reissued, null, userId, now);
                }

                clearance.Issue(await session.NextNumberAsync(today.Year, cancellationToken), VerificationCode.New(), userId, now);
                var content = writer.Write(DocumentOf(clearance, await store.FactsAsync(clearance, cancellationToken), (await calendars.GetAsync(cancellationToken)).Zone));
                var document = new CrewGeneratedDocument
                {
                    ClientId = clearance.ClientId,
                    DeploymentClearanceId = id,
                    Level = SummaryLevel.Status,
                    StorageKey = StorageKeys.New(clearance.ClientId, now),
                    Sha256 = HashOf(content),
                    SizeBytes = content.LongLength,
                };
                stored = document.StorageKey;
                using var stream = new MemoryStream(content, writable: false);
                await storage.SaveAsync(stored, stream, cancellationToken);
                session.Add(document);
                return null;
            }, saved: () => issued = true);
            return result;
        }
        finally
        {
            if (stored is not null && !issued)
            {
                await storage.TryDeleteAsync(stored, CancellationToken.None);
            }
        }
    }

    private static ClearanceDocument DocumentOf(DeploymentClearance clearance, ClearanceFacts facts, TimeZoneInfo zone) => new(
        facts.CompanyName,
        clearance.Number!,
        clearance.VerificationCode!,
        $"{facts.Crew.FamilyName}, {facts.Crew.GivenName}",
        facts.Crew.EmployeeNumber,
        clearance.Position,
        clearance.Vessel!,
        ClearanceNames.TextOf(clearance.DeploymentType),
        clearance.JoinDate!.Value,
        clearance.WithRestrictions,
        clearance.ValidFrom!.Value,
        clearance.ValidUntil!.Value,
        new ClearanceSignatory(clearance.ApproverName!, clearance.ApproverTitle!),
        TimeZoneInfo.ConvertTime(clearance.ApprovedAt!.Value, zone),
        TimeZoneInfo.ConvertTime(clearance.IssuedAt!.Value, zone));

    public async Task<DeploymentClearanceResult> NotifyAsync(int id, CancellationToken cancellationToken)
    {
        var told = 0;
        var result = await ChangeAsync(id, null, ToCreate, cancellationToken, async (session, clearance, facts, today) =>
        {
            var userId = currentUser.UserId!.Value;
            if (clearance.CreatedBy != userId)
            {
                return clearance.IsDraft ? NotAuthor(clearance) : Refused(ClearanceCodes.NotYours, clearance);
            }

            if (clearance.NotifiedAt is not null)
            {
                return Conflict(ClearanceCodes.AlreadyNotified, clearance);
            }

            if (DeploymentClearanceRules.ValidityOf(clearance, facts, today) is not (DeploymentClearanceValidity.Valid or DeploymentClearanceValidity.NotYetValid))
            {
                return Conflict(ClearanceCodes.NotValid, clearance);
            }

            var now = clock.GetUtcNow();
            var verifiers = (await session.VerifiersAsync(cancellationToken)).Where(u => u != userId).ToList();
            told = verifiers.Count;
            clearance.Notify(now);
            session.Notify(NotificationKind.ClearanceIssued, id, verifiers);
            session.Add(new DeploymentClearanceIssuedEvent(clearance.ClientId, clearance.CrewMemberId, id).ToOutbox(), now);
            return null;
        }, versioned: false);
        return result.Outcome == RecordDraftOutcome.Done ? result with { View = null, Notified = new ClearanceNotifiedView(told) } : result;
    }

    public Task<DeploymentClearanceResult> RevokeAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken) =>
        ChangeAsync(id, input.Version, [Permissions.CrewRecordsView, Permissions.CrewRecordsRevokeClearance], cancellationToken, async (session, clearance, _, _) =>
        {
            if (clearance.IsDraft && clearance.CreatedBy != currentUser.UserId)
            {
                return NotAuthor(clearance);
            }

            if (clearance.Status != DeploymentClearanceStatus.Issued)
            {
                return Conflict(ClearanceCodes.Closed, clearance);
            }

            var errors = new FieldErrors();
            var note = RecordDraftRules.Text(input.Note, DeploymentClearance.RevokeNoteMaxLength, ClearanceFields.Note, errors);
            var reason = MedicalRequestText.Normalize(input.ReasonCode);
            CheckReason(ClearanceRevocation.Reasons.Any(r => r.Code == reason), reason == ClearanceRevocation.Other, note, errors);
            if (!errors.IsEmpty)
            {
                return Invalid(errors, clearance);
            }

            var userId = currentUser.UserId!.Value;
            clearance.Revoke(reason!, note, userId, clock.GetUtcNow());

            // Whoever was told that they can rely on it is told that they can't.
            IEnumerable<int> told = clearance.NotifiedAt is null ? [] : await session.VerifiersAsync(cancellationToken);
            session.Notify(NotificationKind.ClearanceRevoked, id, told.Concat(clearance.CreatedBy is { } author ? [author] : []).Distinct().Where(u => u != userId));
            return null;
        });

    private static void CheckReason(bool known, bool needsNote, string? note, FieldErrors errors)
    {
        if (!known)
        {
            errors.Add(ClearanceFields.ReasonCode, ChooseReason);
        }
        else if (needsNote && note is null && !errors.Has(ClearanceFields.Note))
        {
            errors.Add(ClearanceFields.Note, NoteRequired);
        }
    }

    // ---- Read ----

    public async Task<DeploymentClearanceResult> GetAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsView) is { } missing)
        {
            return missing;
        }

        if (await store.FindAsync(id, cancellationToken) is not { } clearance)
        {
            return DeploymentClearanceResult.NotFound;
        }

        return clearance.IsDraft && clearance.CreatedBy != currentUser.UserId ? NotAuthor(clearance) : await ViewAsync(clearance, cancellationToken);
    }

    public async Task<DeploymentClearanceResult> FileAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsView) is { } missing)
        {
            return missing;
        }

        if (await store.FindAsync(id, cancellationToken) is not { } clearance || (clearance.IsDraft && clearance.CreatedBy != currentUser.UserId))
        {
            return DeploymentClearanceResult.NotFound;
        }

        if (!MayDownload)
        {
            return new DeploymentClearanceResult(RecordDraftOutcome.Refused, clearance.CrewMemberId, id, MissingPermission: Permissions.CrewRecordsCreateClearance);
        }

        if (clearance.Status != DeploymentClearanceStatus.Issued)
        {
            return Conflict(clearance.Status == DeploymentClearanceStatus.Revoked ? ClearanceCodes.NotValid : ClearanceCodes.NotApproved, clearance);
        }

        // The file as it was made: one that was changed or lost in storage isn't served.
        if (await store.DocumentAsync(id, cancellationToken) is { } document)
        {
            await using var file = await storage.OpenReadAsync(document.StorageKey, cancellationToken);
            if (file is not null)
            {
                using var copy = new MemoryStream();
                await file.CopyToAsync(copy, cancellationToken);
                var content = copy.ToArray();
                if (HashOf(content) == document.Sha256)
                {
                    return new DeploymentClearanceResult(
                        RecordDraftOutcome.Done, clearance.CrewMemberId, id, File: new SummaryFile($"{clearance.Number}.pdf", content, Clinical: false));
                }
            }
        }

        return Conflict(ClearanceCodes.FileUnavailable, clearance);
    }

    public async Task<ClearanceApprovalsView?> ApprovalsAsync(bool decided, CancellationToken cancellationToken)
    {
        if (Missing(ToDecide) is not null)
        {
            return null;
        }

        var userId = currentUser.UserId!.Value;
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var pending = (await store.ApprovalsAsync(userId, decided: false, int.MaxValue, cancellationToken))
            .Select(f =>
            {
                var due = ApprovalEngine.DueAt(f.Approval, calendar);
                return f.Item with { DueAt = due, Overdue = due < now };
            })
            .OrderBy(i => i.DueAt).ThenBy(i => i.Id)
            .ToList();
        return new ClearanceApprovalsView(
            pending.Count, decided ? [.. (await store.ApprovalsAsync(userId, decided: true, MaxDecided, cancellationToken)).Select(f => f.Item)] : pending);
    }

    public async Task<ClearanceReasonsView> ReasonsAsync(CancellationToken cancellationToken) => new(
        await store.RejectionReasonsAsync(cancellationToken), [.. ClearanceRevocation.Reasons.Select(r => new RecordUpdateReasonView(r.Code, r.Name))]);

    // ---- Verify ----

    public async Task<DeploymentClearanceResult> VerifyAsync(ClearanceVerifyInput input, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsVerifyClearance) is { } missing)
        {
            return missing;
        }

        var number = MedicalRequestText.Normalize(input.Number)?.ToUpperInvariant();
        var code = DeploymentClearanceRules.NormalizeCode(input.Code);
        var errors = new FieldErrors();
        if (number is null)
        {
            errors.Add(ClearanceFields.Number, EnterNumberAndCode);
        }

        if (string.IsNullOrEmpty(code))
        {
            errors.Add(ClearanceFields.Code, EnterNumberAndCode);
        }

        if (!errors.IsEmpty)
        {
            return new DeploymentClearanceResult(RecordDraftOutcome.Invalid, Errors: errors.ToDictionary());
        }

        if (ClearanceNumber.IsValid(number)
            && await store.IssuedAsync(null, number, cancellationToken) is var (clearance, crew)
            && Matches(clearance.VerificationCode!, code!))
        {
            return await VerifiedAsync(clearance, crew, cancellationToken);
        }

        if (SummaryNumber.IsValid(number) && await store.SummaryAsync(number!, cancellationToken) is { } summary && Matches(summary.VerificationCode, code!))
        {
            return new DeploymentClearanceResult(RecordDraftOutcome.Done, summary.CrewMemberId, summary.Id, Verification: new VerificationView(
                ClearanceNames.Summary, summary.Number, null, summary.EmployeeNumber, summary.CrewName, null, null, null, summary.GeneratedAt));
        }

        return DeploymentClearanceResult.NotFound;
    }

    public async Task<DeploymentClearanceResult> VerificationAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsVerifyClearance) is { } missing)
        {
            return missing;
        }

        return await store.IssuedAsync(id, null, cancellationToken) is var (clearance, crew)
            ? await VerifiedAsync(clearance, crew, cancellationToken)
            : DeploymentClearanceResult.NotFound;
    }

    private async Task<DeploymentClearanceResult> VerifiedAsync(DeploymentClearance clearance, DraftCrew crew, CancellationToken cancellationToken)
    {
        var row = crew.IsActive ? await records.FindAsync(crew.Id, cancellationToken) : null;
        var validity = ValidityOf(clearance, row is null ? null : FactsOf(row), await TodayAsync(cancellationToken));
        return new DeploymentClearanceResult(RecordDraftOutcome.Done, clearance.CrewMemberId, clearance.Id, Verification: new VerificationView(
            ClearanceNames.Clearance, clearance.Number!, validity, crew.EmployeeNumber, $"{crew.FamilyName}, {crew.GivenName}", clearance.Vessel, clearance.ValidFrom, clearance.ValidUntil,
            clearance.IssuedAt!.Value));
    }

    /// <summary>In constant time, so the answer's speed doesn't tell how much of a code is right.</summary>
    private static bool Matches(string expected, string given) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));

    // ---- Shared ----

    /// <summary>One change to a locked clearance, saved, and the clearance as it is then.</summary>
    /// <param name="change">Answers why it can't be done, or null.</param>
    private async Task<DeploymentClearanceResult> ChangeAsync(
        int id,
        uint? version,
        string[] needed,
        CancellationToken cancellationToken,
        Func<IDeploymentClearanceSession, DeploymentClearance, CrewRecordFacts, DateOnly, Task<DeploymentClearanceResult?>> change,
        bool versioned = true,
        Action? saved = null)
    {
        if (Missing(needed) is { } missing)
        {
            return missing;
        }

        await using (var session = await store.BeginAsync(cancellationToken))
        {
            if (await session.LockAsync(id, cancellationToken) is not { } clearance
                || await records.FindAsync(clearance.CrewMemberId, cancellationToken) is not { } row)
            {
                return DeploymentClearanceResult.NotFound;
            }

            var before = clearance.Version;
            if (versioned && version is null)
            {
                return clearance.IsDraft && clearance.CreatedBy != currentUser.UserId
                    ? NotAuthor(clearance)
                    : new DeploymentClearanceResult(
                        RecordDraftOutcome.Invalid, clearance.CrewMemberId, id,
                        Errors: new Dictionary<string, string[]> { [ClearanceFields.Version] = [RecordDraftService.VersionRequired] });
            }

            // Who may do it, and whether it is still possible, comes before whether the screen was up to date.
            if (await change(session, clearance, FactsOf(row), await TodayAsync(cancellationToken)) is { } refused)
            {
                return refused;
            }

            if ((versioned && version != before) || !await session.CommitAsync(cancellationToken))
            {
                return Conflict(ClearanceCodes.StaleVersion, clearance);
            }

            saved?.Invoke();
        }

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Why an approval or an issue has to stop now, or null.</summary>
    private async Task<DeploymentClearanceResult?> CannotGoOnAsync(DeploymentClearance clearance, CrewRecordFacts facts, DateOnly today, CancellationToken cancellationToken)
    {
        if (!DeploymentClearanceRules.StillReady(clearance, facts, today))
        {
            return Conflict(ClearanceCodes.NotReady, clearance);
        }

        var maxMonths = (await store.FactsAsync(clearance, cancellationToken)).MaxMonths;
        return clearance.ValidUntil > DeploymentClearanceRules.LatestValidUntil(facts, clearance.ValidFrom!.Value, maxMonths) || clearance.ValidUntil < today
            ? Conflict(ClearanceCodes.ValidUntilTooLate, clearance)
            : null;
    }

    private async Task<ClearanceApproverView?> OfficerAsync(DeploymentClearance clearance, CancellationToken cancellationToken) =>
        (await store.ApproversAsync(clearance.CreatedBy ?? 0, cancellationToken)).SingleOrDefault(a => a.Id == clearance.ApproverId);

    private bool MayIssue(DeploymentClearance clearance) =>
        (clearance.CreatedBy == currentUser.UserId && permissions.Has(Permissions.CrewRecordsCreateClearance))
        || (clearance.ApproverId == currentUser.UserId && permissions.Has(Permissions.CrewRecordsApproveClearance));

    private bool MayDownload =>
        permissions.Has(Permissions.CrewRecordsCreateClearance) || permissions.Has(Permissions.CrewRecordsApproveClearance)
        || permissions.Has(Permissions.CrewRecordsRevokeClearance);

    private async Task<DeploymentClearanceResult> ViewAsync(DeploymentClearance clearance, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId!.Value;
        var clinical = CrewRecordAccess.Of(permissions).Clinical;
        var facts = await store.FactsAsync(clearance, cancellationToken);
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var today = calendar.DateOf(now);
        var row = await records.FindAsync(clearance.CrewMemberId, cancellationToken);
        var health = row is null ? CrewRecordRowView.NoFacts : FactsOf(row);
        var checks = clearance.IsOpen ? await ChecksAsync(clearance.CrewMemberId, health, today, cancellationToken) : null;
        var validity = DeploymentClearanceRules.ValidityOf(clearance, row is null ? null : health, today);
        var officer = await OfficerAsync(clearance, cancellationToken);
        string? Name(int? user) => user is { } known ? facts.Names.GetValueOrDefault(known) : null;
        var own = clearance.CreatedBy == userId;
        var creates = ToCreate.All(permissions.Has);
        var due = facts.Approval is { } approval ? ApprovalEngine.DueAt(approval, calendar) : null;
        var relied = validity is DeploymentClearanceValidity.Valid or DeploymentClearanceValidity.NotYetValid;
        var restrictions = clinical ? clearance.Restrictions : null;
        return new DeploymentClearanceResult(RecordDraftOutcome.Done, clearance.CrewMemberId, clearance.Id, ClinicalContent: restrictions is not null, View: new DeploymentClearanceView(
            clearance.Id,
            clearance.Version,
            ClearanceNames.Of(clearance.Status),
            validity is { } known ? ClearanceNames.Of(known) : null,
            facts.CompanyName,
            new DraftCrewView(facts.Crew.Id, facts.Crew.EmployeeNumber, $"{facts.Crew.FamilyName}, {facts.Crew.GivenName}", facts.Crew.Rank, facts.Crew.Vessel),
            clearance.DeploymentId,
            ClearanceNames.Of(clearance.DeploymentType),
            clearance.Vessel,
            clearance.Position,
            clearance.JoinDate,
            clearance.EndDate,
            clearance.ValidFrom,
            clearance.ValidUntil,
            clearance.IsDraft ? DeploymentClearanceRules.HasRestrictions(health) : clearance.WithRestrictions,
            restrictions,
            checks,
            clearance.IsOpen ? DeploymentClearanceRules.LatestValidUntil(health, clearance.ValidFrom ?? today, facts.MaxMonths) : null,
            clearance.ApproverId is not { } approverId ? null : new ClearanceApprovalView(
                approverId,
                clearance.ApproverName ?? Name(approverId),
                clearance.ApproverTitle ?? officer?.Title,
                officer is not null,
                due,
                due < now,
                facts.Decision?.Decision switch { ApprovalDecisionKind.Approved => "approved", ApprovalDecisionKind.Rejected => "rejected", _ => null },
                facts.Decision?.DecidedAt,
                facts.RejectionReasonName,
                clinical ? facts.Decision?.Note : null),
            Name(clearance.CreatedBy),
            clearance.CreatedAt,
            clearance.SubmittedAt,
            clearance.Number,
            clearance.VerificationCode is { } code && MayDownload ? VerificationCode.Display(code) : null,
            clearance.IssuedAt,
            Name(clearance.IssuedBy),
            clearance.NotifiedAt,
            clearance.Status != DeploymentClearanceStatus.Revoked ? null : new ClearanceRevokedView(
                clearance.ClosedAt!.Value, Name(clearance.ClosedBy), clearance.RevokeReasonCode!, ClearanceRevocation.NameOf(clearance.RevokeReasonCode!),
                clinical ? clearance.RevokeNote : null),
            clearance.ReplacesId,
            new ClearanceActions(
                Edit: own && creates && clearance.IsDraft,
                Withdraw: clearance.IsOpen && (own || permissions.Has(Permissions.CrewRecordsRevokeClearance)),
                Decide: clearance.IsPending && !own && clearance.ApproverId == userId && ToDecide.All(permissions.Has),
                Issue: clearance.Status == DeploymentClearanceStatus.Approved && MayIssue(clearance),
                Download: clearance.Status == DeploymentClearanceStatus.Issued && MayDownload,
                Notify: own && creates && relied && clearance.NotifiedAt is null,
                Revoke: clearance.Status == DeploymentClearanceStatus.Issued && permissions.Has(Permissions.CrewRecordsRevokeClearance),
                Replace: clearance.Status == DeploymentClearanceStatus.Issued && creates)));
    }

    /// <summary>The required certificates at status level: one with a problem reads like having none.</summary>
    private async Task<ClearanceChecksView> ChecksAsync(int crewId, CrewRecordFacts facts, DateOnly today, CancellationToken cancellationToken)
    {
        var certificates = await records.CertificatesAsync(crewId, cancellationToken);
        var lines = CrewCompliance.Lines(certificates.Certificates, certificates.Requirements, today).Where(l => l.Required || l.ToBeConfirmed).ToList();
        return new ClearanceChecksView(
            DeploymentClearanceRules.IsReady(facts, today),
            DeploymentClearanceRules.HasRestrictions(facts),
            DeploymentClearanceRules.ReasonOf(facts, today),
            CertificateLineView.For(lines, certificates.Types, new CrewRecordAccess(Clinical: false)),
            DeploymentClearanceRules.CertificatesValidUntil(facts));
    }

    private static CrewRecordFacts FactsOf(CrewRecordRow row) => row.Facts ?? CrewRecordRowView.NoFacts;

    private static string? ValidityOf(DeploymentClearance clearance, CrewRecordFacts? facts, DateOnly today) =>
        DeploymentClearanceRules.ValidityOf(clearance, facts, today) is { } validity ? ClearanceNames.Of(validity) : null;

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    /// <summary>The first permission the user lacks; signed out counts as lacking it.</summary>
    private DeploymentClearanceResult? Missing(params string[] needed) =>
        needed.FirstOrDefault(p => currentUser.UserId is null || !permissions.Has(p)) is { } code
            ? new DeploymentClearanceResult(RecordDraftOutcome.Refused, MissingPermission: code)
            : null;

    private DeploymentClearanceResult? NotDraftOfMine(DeploymentClearance clearance) => (clearance.IsDraft, clearance.CreatedBy == currentUser.UserId) switch
    {
        (true, true) => null,
        (true, false) => NotAuthor(clearance),
        (false, true) => Conflict(ClearanceCodes.Closed, clearance),
        _ => Refused(ClearanceCodes.NotYours, clearance),
    };

    private static DeploymentClearanceResult NotAuthor(DeploymentClearance clearance) => new(RecordDraftOutcome.NotAuthor, clearance.CrewMemberId, clearance.Id);

    private static DeploymentClearanceResult Refused(string code, DeploymentClearance clearance) =>
        new(RecordDraftOutcome.Refused, clearance.CrewMemberId, clearance.Id, code);

    private static DeploymentClearanceResult Conflict(string code, DeploymentClearance clearance) =>
        new(RecordDraftOutcome.Conflict, clearance.CrewMemberId, clearance.Id, code);

    private static DeploymentClearanceResult Invalid(FieldErrors errors, DeploymentClearance clearance) =>
        new(RecordDraftOutcome.Invalid, clearance.CrewMemberId, clearance.Id, Errors: errors.ToDictionary());

    private static string HashOf(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
