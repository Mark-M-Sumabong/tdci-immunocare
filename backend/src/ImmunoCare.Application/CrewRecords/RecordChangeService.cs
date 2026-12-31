using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>
/// Record updates (crew-medical-records.md, E2) and the next review (E8). Every command is one transaction that locks the
/// update, and the crew member's records when it changes them, and checks the user again. The new values are on a draft
/// entry that only this service opens; applying the update makes that draft the record, by the wizard's own rules.
/// Decisions use the approval engine of the medical requests.
/// </summary>
public sealed class RecordChangeService(
    IRecordChangeStore store,
    IRecordDrafts drafts,
    ICrewRecordStore records,
    IFileStorage storage,
    IAttachmentScanner scanner,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRecordChanges
{
    public const string ChooseType = "Choose the update type.";
    public const string ChooseRecord = "Choose the record to update.";
    public const string NotForExam = "An examination can only be corrected. Create a new medical record for a new examination.";
    public const string NoRecordForAdd = "A new certificate doesn't change an existing record.";
    public const string RecordNotInUse = "This record is not in use any more.";
    public const string ChooseReason = "Choose the reason.";
    public const string ChooseNeededBy = "Enter when it is needed.";
    public const string InPast = "The date can't be in the past.";
    public const string ChoosePriority = "Choose the priority.";
    public const string UnknownDeployment = "Choose one of this crew member's assignments.";
    public const string NothingToStartFrom = "Only your own rejected or withdrawn update of this crew member can be started again.";
    public const string CertificateFirst = "Enter the certificate's information first.";
    public const string NoCertificateFile = "This update has no certificate to attach a file to.";
    public const string ConfirmationRequired = "Confirm that the information is accurate and complete.";
    public const string ChooseRejection = "Choose the reason for rejecting it.";
    public const string NoteRequired = "Say why.";

    private const int MaxDecided = 50;

    // ---- Start and read ----

    public async Task<RecordChangeResult> OptionsAsync(int crewId, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsRequestUpdate) is { } missing)
        {
            return missing;
        }

        if (await store.OptionsAsync(crewId, currentUser.UserId!.Value, permissions.Has(Permissions.CrewRecordsEdit), cancellationToken) is not { } facts)
        {
            return RecordChangeResult.NotFound;
        }

        var today = await TodayAsync(cancellationToken);
        var types = facts.Types.ToDictionary(t => t.Id);
        IReadOnlyList<string> TypesFor(bool exam) => [.. RecordChangeRules.TypesFor(exam).Select(RecordChangeNames.Of)];
        return new RecordChangeResult(RecordDraftOutcome.Done, CrewMemberId: crewId, Options: new RecordChangeOptionsView(
            CrewOf(facts.Crew),
            facts.DraftId,
            [.. RecordChangeNames.Types.Keys],
            [
                .. facts.Certificates.OrderBy(c => types[c.CertificateTypeId].SortOrder).ThenByDescending(c => c.IssuedOn).ThenByDescending(c => c.Id)
                    .Select(c => new ChangeableRecordView(
                        RecordChangeRules.CertificateKind, c.Id, types[c.CertificateTypeId].Name, null, c.Number, c.IssuedOn, c.ExpiresOn,
                        c.Outcome == CertificateOutcome.NotAcceptable ? "problem" : CrewRecordCodes.Of(CrewCompliance.StatusOf(c.ExpiresOn, today)),
                        TypesFor(exam: false), facts.PendingCertificates.Contains(c.Id))),
                .. facts.Exams.OrderByDescending(e => e.ExamDate).ThenByDescending(e => e.Id)
                    .Select(e => new ChangeableRecordView(
                        RecordChangeRules.ExamKind, e.Id, null, e.RecordNumber, null, e.ExamDate, null, null, TypesFor(exam: true), facts.PendingExams.Contains(e.Id))),
            ],
            facts.Reasons,
            [.. RecordChangeNames.Priorities.Keys],
            facts.Deployments,
            facts.OpenRequest,
            permissions.Has(Permissions.CrewRecordsApplyUpdate),
            facts.Recent,
            await drafts.OptionsAsync(cancellationToken)));
    }

    public async Task<RecordChangeResult> StartAsync(int crewId, RecordChangeStartInput input, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsRequestUpdate) is { } missing)
        {
            return missing;
        }

        int id;
        await using (var session = await store.BeginAsync(cancellationToken))
        {
            if (await session.CrewAsync(crewId, cancellationToken) is not { IsActive: true } crew)
            {
                return RecordChangeResult.NotFound;
            }

            if (await session.OpenChangeAsync(crewId, currentUser.UserId!.Value, cancellationToken) is { } open)
            {
                id = open;
            }
            else
            {
                var (stop, started) = await NewAsync(session, crew, input, cancellationToken);
                if (started is null)
                {
                    return stop!;
                }

                id = started.Id;
                if (!await session.CommitChangeAsync(null, recalculate: false, cancellationToken))
                {
                    return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
                }
            }
        }

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>The update and its draft entry, with the record's values as they are; not committed yet.</summary>
    private async Task<(RecordChangeResult? Stop, RecordUpdate? Started)> NewAsync(
        IRecordChangeSession session, DraftCrew crew, RecordChangeStartInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        RecordChangeState? earlier = null;
        if (input.FromUpdateId is { } fromId)
        {
            var from = await session.LockChangeAsync(fromId, withCrew: false, cancellationToken);
            if (from is not { Status: RecordChangeStatus.Rejected or RecordChangeStatus.Withdrawn } || from.CreatedBy != currentUser.UserId || from.CrewMemberId != crew.Id)
            {
                return (RecordChangeResult.Invalid(RecordChangeFields.FromUpdateId, NothingToStartFrom, crew.Id), null);
            }

            earlier = await session.ReadChangeAsync(from, cancellationToken);
        }

        var (type, certificateId, entryId, reasonCode) = earlier?.Update is { } source
            ? (source.Type, source.CertificateId, source.EntryId, source.ReasonCode)
            : (Named(input.Type, RecordChangeNames.Types, RecordChangeFields.Type, ChooseType, errors), input.CertificateId, input.EntryId, await ReasonAsync(session, input.ReasonCode, errors, cancellationToken));
        if (type is { } chosen)
        {
            CheckSubject(chosen, certificateId, entryId, errors);
        }

        if (!errors.IsEmpty)
        {
            return (RecordChangeResult.Invalid(errors, crew.Id), null);
        }

        var certificate = certificateId is { } wantedCertificate ? await session.CertificateAsync(crew.Id, wantedCertificate, cancellationToken) : null;
        var exam = entryId is { } wantedEntry ? await session.CurrentRecordAsync(crew.Id, wantedEntry, cancellationToken) : null;
        if (type != RecordChangeType.Add && certificate is null && exam is null)
        {
            return earlier is not null
                ? (RecordChangeResult.Conflict(RecordChangeCodes.StaleRecord, crew.Id), null)
                : (RecordChangeResult.Invalid(certificateId is null ? RecordChangeFields.EntryId : RecordChangeFields.CertificateId, RecordNotInUse, crew.Id), null);
        }

        if (type != RecordChangeType.Add && await session.IsPendingAsync(certificateId, entryId, cancellationToken))
        {
            return (RecordChangeResult.Conflict(RecordChangeCodes.UpdatePending, crew.Id), null);
        }

        var update = new RecordUpdate
        {
            ClientId = session.ClientId,
            CrewMemberId = crew.Id,
            Type = type!.Value,
            CertificateId = certificateId,
            EntryId = entryId,
            ReasonCode = reasonCode!,
        };
        if (earlier is not null)
        {
            // Only what is still true: the date may have passed, and the assignment ended.
            update.NeededBy = earlier.Update.NeededBy >= await TodayAsync(cancellationToken) ? earlier.Update.NeededBy : null;
            update.Priority = earlier.Update.Priority;
            update.DeploymentId = earlier.Update.DeploymentId is { } deployment && await session.HasDeploymentAsync(crew.Id, deployment, cancellationToken) ? deployment : null;
        }

        session.Add(update);
        await session.SaveAsync(cancellationToken);

        var draft = new MedicalRecordEntry
        {
            ClientId = session.ClientId,
            CrewMemberId = crew.Id,
            Kind = exam is null ? RecordEntryKind.CertificateFiling : RecordEntryKind.MedicalRecord,
            Source = RecordEntrySource.Manual,
            RecordUpdateId = update.Id,
            StartVesselId = crew.Vessel?.Id,
        };
        if (exam is not null)
        {
            RecordDraftService.CopyTo(draft, exam);
        }
        else
        {
            draft.Coverage = type == RecordChangeType.EndUse ? [] : [RecordCoverage.Certificates];
            draft.Notes = earlier is null ? RecordChangeRules.RemarksOf(certificate) : null;
            // A corrected certificate keeps the validity rule it was filed under.
            draft.Purpose = type == RecordChangeType.Correct ? certificate!.Entry.Purpose : null;
        }

        if (earlier is not null)
        {
            CopyValues(draft, earlier.Record.Draft);
        }

        session.Add(draft);
        await session.SaveAsync(cancellationToken);

        // A rejected update's values over the certificate as it is; its files stay with it.
        if (type != RecordChangeType.EndUse && (earlier?.NewCertificate ?? certificate) is { } values)
        {
            session.Add(new CrewCertificate
            {
                ClientId = session.ClientId,
                CrewMemberId = crew.Id,
                EntryId = draft.Id,
                Entry = draft,
                CertificateTypeId = values.CertificateTypeId,
                Issuer = values.Issuer,
                Number = values.Number,
                IssuedOn = values.IssuedOn,
                ExpiresOn = values.ExpiresOn,
                Outcome = values.Outcome,
                ReplacesCertificateId = certificate?.Id,
            });
        }

        if (type == RecordChangeType.EndUse && earlier?.Record.Withdrawals.FirstOrDefault() is { } withdrawal)
        {
            session.Add(Withdrawal(draft, certificate!.Id, withdrawal.Reason));
        }

        return (null, update);
    }

    private static void CheckSubject(RecordChangeType type, int? certificateId, int? entryId, FieldErrors errors)
    {
        if (type == RecordChangeType.Add)
        {
            if (certificateId is not null || entryId is not null)
            {
                errors.Add(certificateId is not null ? RecordChangeFields.CertificateId : RecordChangeFields.EntryId, NoRecordForAdd);
            }
        }
        else if ((certificateId is null) == (entryId is null))
        {
            errors.Add(RecordChangeFields.CertificateId, ChooseRecord);
        }
        else if (entryId is not null && type != RecordChangeType.Correct)
        {
            errors.Add(RecordChangeFields.Type, NotForExam);
        }
    }

    /// <summary>What was typed into the earlier update; a request's own facts can't have been.</summary>
    private static void CopyValues(MedicalRecordEntry draft, MedicalRecordEntry earlier)
    {
        draft.Notes = earlier.Notes;
        if (draft.Kind != RecordEntryKind.MedicalRecord)
        {
            return;
        }

        draft.PhysicianName = earlier.PhysicianName;
        draft.PhysicianLicense = earlier.PhysicianLicense;
        if (draft.MedicalRequestId is null)
        {
            draft.ExamDate = earlier.ExamDate;
            draft.ClinicId = earlier.ClinicId;
            draft.ExternalProvider = earlier.ExternalProvider;
            draft.Outcome = earlier.Outcome;
            draft.RestrictionSummary = earlier.RestrictionSummary;
        }
    }

    public async Task<RecordChangeResult> GetAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        // Never committed: the rows are changed at the end only to work out what applying the update would give.
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, update, approver) = await ReadableAsync(session, id, withCrew: false, cancellationToken);
        if (update is null)
        {
            return stop!;
        }

        var state = await session.ReadChangeAsync(update, cancellationToken);
        return new RecordChangeResult(RecordDraftOutcome.Done, await ViewAsync(state, approver!, cancellationToken), CrewMemberId: update.CrewMemberId);
    }

    public async Task<RecordChangeResult> DocumentAsync(int id, int documentId, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, update, _) = await ReadableAsync(session, id, withCrew: false, cancellationToken);
        if (update is null)
        {
            return stop!;
        }

        if ((await session.ReadChangeAsync(update, cancellationToken)).Record.Files.Find(f => f.Id == documentId) is not { } file)
        {
            return RecordChangeResult.NotFound;
        }

        var key = file.StorageKey;
        return new RecordChangeResult(
            RecordDraftOutcome.Done,
            File: new RecordFileContent(file.OriginalFileName, file.ContentType, token => storage.OpenReadAsync(key, token)),
            CrewMemberId: update.CrewMemberId);
    }

    // ---- The draft ----

    public Task<RecordChangeResult> SaveStepAsync(int id, RecordChangeStepInput input, CancellationToken cancellationToken) =>
        ChangeDraftAsync(id, cancellationToken, async (session, state) =>
        {
            var crewId = state.Update.CrewMemberId;
            var step = input.Step?.Trim().ToLowerInvariant();
            var errors = new FieldErrors();
            if (step is null || !RecordChangeSteps.All.Contains(step))
            {
                errors.Add(RecordChangeFields.Step, RecordDraftService.UnknownStep);
            }

            CheckVersion(input.Version, errors);
            if (!errors.IsEmpty)
            {
                return RecordChangeResult.Invalid(errors, crewId);
            }

            if (input.Version != state.Update.Version)
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
            }

            var values = input.Values ?? new RecordChangeValues();
            var today = await TodayAsync(cancellationToken);
            await (step == RecordChangeSteps.Request
                ? ApplyRequestAsync(session, state, values, today, input.Complete, errors, cancellationToken)
                : ApplyInformationAsync(session, state, values, today, input.Complete, errors, cancellationToken));
            return errors.IsEmpty ? null : RecordChangeResult.Invalid(errors, crewId);
        });

    private static async Task ApplyRequestAsync(
        IRecordChangeSession session, RecordChangeState state, RecordChangeValues values, DateOnly today, bool complete, FieldErrors errors, CancellationToken cancellationToken)
    {
        var update = state.Update;
        var reason = values.ReasonCode?.Trim() == update.ReasonCode ? update.ReasonCode : await ReasonAsync(session, values.ReasonCode, errors, cancellationToken);
        var priority = values.Priority is null && !complete ? update.Priority : Named(values.Priority, RecordChangeNames.Priorities, RecordChangeFields.Priority, ChoosePriority, errors);
        if (values.NeededBy is null && complete)
        {
            errors.Add(RecordChangeFields.NeededBy, ChooseNeededBy);
        }
        else if (values.NeededBy < today)
        {
            errors.Add(RecordChangeFields.NeededBy, InPast);
        }

        if (values.DeploymentId is { } deployment && deployment != update.DeploymentId && !await session.HasDeploymentAsync(update.CrewMemberId, deployment, cancellationToken))
        {
            errors.Add(RecordChangeFields.DeploymentId, UnknownDeployment);
        }

        if (!errors.IsEmpty)
        {
            return;
        }

        update.ReasonCode = reason!;
        update.Priority = priority!.Value;
        update.NeededBy = values.NeededBy;
        update.DeploymentId = values.DeploymentId;
        update.ClosesRequest = values.ClosesRequest == true && state.Record.OpenUpdate is not null;
    }

    private static async Task ApplyInformationAsync(
        IRecordChangeSession session, RecordChangeState state, RecordChangeValues values, DateOnly today, bool complete, FieldErrors errors, CancellationToken cancellationToken)
    {
        var record = state.Record;
        var draft = record.Draft;
        if (state.OfExam)
        {
            var clinicOffered = values.ClinicId == draft.ClinicId
                || (values.ClinicId is { } clinicId && await session.OfferedClinicAsync(clinicId, cancellationToken) is not null);
            var found = new FieldErrors();
            RecordDraftRules.ApplyDetailsStep(
                draft,
                new RecordDraftValues
                {
                    ExamDate = values.ExamDate,
                    ClinicId = values.ClinicId,
                    ExternalProvider = values.ExternalProvider,
                    PhysicianName = values.PhysicianName,
                    PhysicianLicense = values.PhysicianLicense,
                    Outcome = values.FitnessOutcome,
                    RestrictionSummary = values.RestrictionSummary,
                    Notes = values.Remarks,
                },
                request: null, keepsRequest: draft.MedicalRequestId is not null, clinicOffered, today, complete, found);
            Take(found, ExamFieldNames, errors);
            return;
        }

        var remarks = RecordDraftRules.Text(values.Remarks, MedicalRecordEntry.NotesMaxLength, RecordChangeFields.Remarks, errors);
        if (state.Update.Type == RecordChangeType.EndUse)
        {
            EndUse(session, state, values.WithdrawReason?.Trim(), complete, errors);
        }
        else
        {
            var certificate = state.NewCertificate;
            var form = new RecordCertificateInput(
                null, null,
                state.Subject is { } subject ? record.Types.First(t => t.Id == subject.CertificateTypeId).Code : values.CertificateType,
                values.Issuer, values.Number, RecordChangeRules.Iso(values.IssuedOn), RecordChangeRules.Iso(values.ExpiresOn), values.CertificateOutcome,
                state.Subject?.Id.ToString(CultureInfo.InvariantCulture));
            CrewCertificate? retyped = null;
            if (certificate is not null && RecordDraftRules.TypeOf(record, form) is { } type && type.Id != certificate.CertificateTypeId)
            {
                // A certificate's type is part of its key: another type is another row, with the same file.
                (retyped, certificate) = (certificate, null);
            }

            var target = certificate ?? new CrewCertificate
            {
                ClientId = draft.ClientId, CrewMemberId = draft.CrewMemberId, EntryId = draft.Id, Entry = draft, CrewRecordAttachmentId = retyped?.CrewRecordAttachmentId,
            };
            var found = new FieldErrors();
            RecordDraftRules.ApplyCertificate(record, target, certificate is not null, form, today, found);
            Take(found, CertificateFieldNames, errors);
            if (errors.IsEmpty && certificate is null)
            {
                if (retyped is not null)
                {
                    session.Remove(retyped);
                    record.Certificates.Remove(retyped);
                }

                session.Add(target);
                record.Certificates.Add(target);
            }

            if (errors.IsEmpty && record.Files.Find(f => f.Id == target.CrewRecordAttachmentId) is { } file)
            {
                file.DocumentTypeId = CertificateDocumentType(record, target).Id;
            }
        }

        if (errors.IsEmpty)
        {
            draft.Notes = remarks;
        }
    }

    private static void EndUse(IRecordChangeSession session, RecordChangeState state, string? reason, bool complete, FieldErrors errors)
    {
        if (string.IsNullOrEmpty(reason) ? complete : !WithdrawalReasons.Choices.Contains(reason))
        {
            errors.Add(RecordChangeFields.WithdrawReason, string.IsNullOrEmpty(reason) ? ChooseReason : RecordDraftRules.UnknownChoice);
        }

        if (!errors.IsEmpty)
        {
            return;
        }

        var planned = state.Record.Withdrawals.FirstOrDefault();
        if (string.IsNullOrEmpty(reason))
        {
            if (planned is not null)
            {
                session.Remove(planned);
                state.Record.Withdrawals.Remove(planned);
            }
        }
        else if (planned is not null)
        {
            planned.Reason = reason;
        }
        else
        {
            session.Add(Withdrawal(state.Record.Draft, state.Update.CertificateId!.Value, reason));
        }
    }

    private static CrewCertificateWithdrawal Withdrawal(MedicalRecordEntry draft, int certificateId, string reason) => new()
    {
        ClientId = draft.ClientId, CrewMemberId = draft.CrewMemberId, EntryId = draft.Id, CertificateId = certificateId, Reason = reason,
    };

    public async Task<RecordChangeResult> DiscardAsync(int id, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, state) = await OwnDraftAsync(session, id, withCrew: false, cancellationToken);
        if (state is null)
        {
            return stop!;
        }

        var crewId = state.Update.CrewMemberId;
        var files = state.Record.Files.Select(f => f.StorageKey).ToList();
        state.Record.Withdrawals.ForEach(session.Remove);
        state.Record.Certificates.ForEach(session.Remove);
        state.Record.Files.ForEach(session.Remove);
        session.Remove(state.Record.Draft);
        session.Remove(state.Update);
        if (!await session.CommitChangeAsync(null, recalculate: false, cancellationToken))
        {
            return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
        }

        foreach (var key in files)
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
        }

        return new RecordChangeResult(RecordDraftOutcome.Done, CrewMemberId: crewId);
    }

    public async Task<RecordChangeResult> AddDocumentAsync(int id, RecordChangeDocumentInput input, CancellationToken cancellationToken)
    {
        await using (var session = await store.BeginAsync(cancellationToken))
        {
            var (stop, state) = await OwnDraftAsync(session, id, withCrew: false, cancellationToken);
            if (state is null)
            {
                return stop!;
            }

            if (state.Stale)
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.StaleRecord, state.Update.CrewMemberId);
            }

            if (await StoreDocumentAsync(session, state, input, cancellationToken) is { } refused)
            {
                return refused;
            }
        }

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Stores the file, then its row; whatever goes wrong, the stored file is removed again.</summary>
    /// <returns>Null when it is saved.</returns>
    private async Task<RecordChangeResult?> StoreDocumentAsync(IRecordChangeSession session, RecordChangeState state, RecordChangeDocumentInput input, CancellationToken cancellationToken)
    {
        var record = state.Record;
        var crewId = state.Update.CrewMemberId;
        CrewCertificate? certificate = null;
        CrewRecordAttachment? earlier = null;
        int typeId;
        if (string.IsNullOrWhiteSpace(input.DocumentTypeId))
        {
            if (state.OfExam || state.Update.Type == RecordChangeType.EndUse)
            {
                return RecordChangeResult.Invalid(AttachmentFields.DocumentTypeId, state.OfExam ? AttachmentMessages.ChooseDocumentType : NoCertificateFile, crewId, AttachmentErrorCodes.DocumentType);
            }

            if (state.NewCertificate is not { } attachTo)
            {
                return RecordChangeResult.Invalid(AttachmentFields.File, CertificateFirst, crewId, AttachmentErrorCodes.Invalid);
            }

            certificate = attachTo;
            earlier = record.Files.Find(f => f.Id == attachTo.CrewRecordAttachmentId);
            typeId = CertificateDocumentType(record, attachTo).Id;
        }
        else if (!int.TryParse(input.DocumentTypeId, NumberStyles.None, CultureInfo.InvariantCulture, out typeId) || record.DocumentTypes.All(t => t.Id != typeId || !t.IsActive))
        {
            return RecordChangeResult.Invalid(AttachmentFields.DocumentTypeId, AttachmentMessages.DocumentTypeUnavailable, crewId, AttachmentErrorCodes.DocumentType);
        }

        var (refused, file) = await RecordFileChecks.CheckAsync(
            record, input.Content, input.FileName, typeId, null, earlier, scanner, clock.GetUtcNow(), cancellationToken);
        if (refused is not null)
        {
            return new RecordChangeResult(refused.Outcome, CrewMemberId: crewId, Code: refused.Code, Errors: refused.Errors);
        }

        if (file is null)
        {
            return null;
        }

        await storage.SaveAsync(file.StorageKey, input.Content!, cancellationToken);
        var saved = false;
        try
        {
            session.Add(file);
            await session.SaveAsync(cancellationToken);
            if (certificate is not null)
            {
                certificate.CrewRecordAttachmentId = file.Id;
            }

            if (earlier is not null)
            {
                session.Remove(earlier);
            }

            saved = await session.CommitChangeAsync(state.Update, recalculate: false, cancellationToken);
        }
        finally
        {
            if (!saved)
            {
                await storage.TryDeleteAsync(file.StorageKey, CancellationToken.None);
            }
        }

        if (saved && earlier is not null)
        {
            await storage.TryDeleteAsync(earlier.StorageKey, CancellationToken.None);
        }

        return saved ? null : RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
    }

    public async Task<RecordChangeResult> RemoveDocumentAsync(int id, int documentId, CancellationToken cancellationToken)
    {
        string? removed = null;
        var result = await ChangeDraftAsync(id, cancellationToken, (session, state) =>
        {
            if (state.Record.Files.Find(f => f.Id == documentId) is not { } file)
            {
                return Task.FromResult<RecordChangeResult?>(RecordChangeResult.NotFound);
            }

            if (state.NewCertificate is { } certificate && certificate.CrewRecordAttachmentId == documentId)
            {
                certificate.CrewRecordAttachmentId = null;
            }

            session.Remove(file);
            removed = file.StorageKey;
            return Task.FromResult<RecordChangeResult?>(null);
        });
        if (removed is not null && result.Outcome == RecordDraftOutcome.Done)
        {
            await storage.TryDeleteAsync(removed, CancellationToken.None);
        }

        return result;
    }

    private static DocumentTypeFacts CertificateDocumentType(RecordDraftState record, CrewCertificate certificate)
    {
        var code = RecordDraftRules.DocumentTypeCodeOf(record.Types.Single(t => t.Id == certificate.CertificateTypeId).Code);
        return record.DocumentTypes.FirstOrDefault(t => t.Code == code) ?? record.DocumentTypes.FirstOrDefault(t => t.Code == StandardDocumentTypes.OtherCode)
            ?? throw new InvalidOperationException("The client's standard document types are missing.");
    }

    // ---- Validate and submit ----

    public async Task<RecordChangeResult> ValidateAsync(int id, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, state) = await OwnDraftAsync(session, id, withCrew: false, cancellationToken);
        if (state is null)
        {
            return stop!;
        }

        var crewId = state.Update.CrewMemberId;
        return state.Stale
            ? RecordChangeResult.Conflict(RecordChangeCodes.StaleRecord, crewId)
            : new RecordChangeResult(RecordDraftOutcome.Done, Validation: ValidationOf(state, await TodayAsync(cancellationToken)), CrewMemberId: crewId);
    }

    public async Task<RecordChangeResult> SubmitAsync(int id, RecordChangeSubmitInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        CheckVersion(input.Version, errors);
        if (input.Confirmed != true)
        {
            errors.Add(RecordChangeFields.Confirmed, ConfirmationRequired);
        }

        if (Missing(Permissions.CrewRecordsRequestUpdate) is { } missing)
        {
            return missing;
        }

        var userId = currentUser.UserId!.Value;
        await using var session = await store.BeginAsync(cancellationToken);
        if (errors.IsEmpty && await session.SubmittedByAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.Id == id && earlier.CreatedBy == userId
                ? new RecordChangeResult(RecordDraftOutcome.Replayed, Submitted: SubmittedView(earlier), CrewMemberId: earlier.CrewMemberId)
                : RecordChangeResult.Conflict(RecordChangeCodes.KeyReused, null);
        }

        var (stop, state) = await OwnDraftAsync(session, id, withCrew: true, cancellationToken);
        if (state is null)
        {
            return stop!;
        }

        var update = state.Update;
        var crewId = update.CrewMemberId;
        if (!errors.IsEmpty)
        {
            return RecordChangeResult.Invalid(errors, crewId);
        }

        if (input.Version != update.Version)
        {
            return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
        }

        if (state.Stale)
        {
            return RecordChangeResult.Conflict(RecordChangeCodes.StaleRecord, crewId);
        }

        if (await session.IsPendingAsync(update.CertificateId, update.EntryId, cancellationToken))
        {
            return RecordChangeResult.Conflict(RecordChangeCodes.UpdatePending, crewId);
        }

        var today = await TodayAsync(cancellationToken);
        if (Failed(state, today) is { } failed)
        {
            return failed;
        }

        ApprovalPolicy? policy = null;
        var direct = !NeedsApproval(state);
        if (!direct)
        {
            policy = ApprovalEngine.Resolve(await session.PoliciesAsync(cancellationToken), ApprovalActionType.RecordUpdate, new ApprovalFacts());
            if (policy is null || ApprovalEngine.CannotStart(policy) is not null)
            {
                return RecordChangeResult.Conflict(ApprovalEngine.NoPolicy, crewId);
            }
        }

        var now = clock.GetUtcNow();
        update.Submit(await session.NextChangeNumberAsync(today.Year, cancellationToken), RecordChangeRules.Fields(state), key, now);
        if (direct)
        {
            await ApplyAsync(session, state, userId, today, now, cancellationToken);
        }
        else
        {
            var approval = ApprovalInstance.StartForRecordUpdate(update.ClientId, update.Id, policy!.Id, [.. policy.Steps.Select(s => s.ToSpec())], now);
            session.Add(approval);
            await session.NotifyApproversAsync(update, approval, cancellationToken);
        }

        return await session.CommitChangeAsync(update, recalculate: direct, cancellationToken)
            ? new RecordChangeResult(RecordDraftOutcome.Done, Submitted: SubmittedView(update), CrewMemberId: crewId)
            : RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
    }

    /// <summary>Makes the prepared draft the record, as the wizard does. The crew member's records are locked.</summary>
    /// <param name="by">Who applies it, or gave the last approval; the record is confirmed by the update's author.</param>
    private static async Task ApplyAsync(IRecordChangeSession session, RecordChangeState state, int by, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var record = state.Record;
        if (record.Base is { } current)
        {
            // Saved first: only one active record per medical request, and a correction keeps the request.
            record.Draft.Supersede(current);
            await session.SaveAsync(cancellationToken);
        }

        RecordDraftRules.Create(record, await session.NextNumberAsync(today.Year, cancellationToken), state.Update.CreatedBy ?? by, now, Guid.NewGuid(), reviewNotes: null);
        record.Withdrawals.ForEach(session.Remove);
        state.Update.Apply(by, now);
        if (state.Update.ClosesRequest && record.OpenUpdate is { } open
            && await session.UpdateRequestAsync(open.Id, cancellationToken) is { IsOpen: true } request)
        {
            request.Fulfil(by, now, record.Draft.Id);
        }
    }

    public async Task<RecordChangeResult> WithdrawAsync(int id, RecordChangeVersionInput input, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        await using (var session = await store.BeginAsync(cancellationToken))
        {
            if (await session.LockChangeAsync(id, withCrew: false, cancellationToken) is not { } update)
            {
                return RecordChangeResult.NotFound;
            }

            var crewId = update.CrewMemberId;
            if (update.CreatedBy != currentUser.UserId)
            {
                return new RecordChangeResult(RecordDraftOutcome.NotAuthor, CrewMemberId: crewId);
            }

            if (input.Version is null)
            {
                return RecordChangeResult.Invalid(RecordChangeFields.Version, RecordDraftService.VersionRequired, crewId);
            }

            if (!update.IsPending)
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.Closed, crewId);
            }

            if (input.Version != update.Version)
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
            }

            var now = clock.GetUtcNow();
            var state = await session.ReadChangeAsync(update, cancellationToken);
            state.Approval!.Withdraw(now);
            update.Withdraw(currentUser.UserId!.Value, now);
            if (!await session.CommitChangeAsync(update, recalculate: false, cancellationToken))
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
            }
        }

        return await GetAsync(id, cancellationToken);
    }

    // ---- The decision ----

    public Task<RecordChangeResult> ApproveAsync(int id, RecordChangeDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        DecideAsync(id, ApprovalDecisionKind.Approved, input, idempotencyKey, cancellationToken);

    public Task<RecordChangeResult> RejectAsync(int id, RecordChangeDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        DecideAsync(id, ApprovalDecisionKind.Rejected, input, idempotencyKey, cancellationToken);

    private async Task<RecordChangeResult> DecideAsync(
        int id, ApprovalDecisionKind decision, RecordChangeDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        CheckVersion(input.Version, errors);
        var note = RecordDraftRules.Text(input.Note, ApprovalStepDecision.NoteMaxLength, RecordChangeFields.Note, errors);
        var reason = decision == ApprovalDecisionKind.Rejected ? MedicalRequestText.Normalize(input.ReasonCode) : null;
        var userId = currentUser.UserId!.Value;
        var outcome = RecordDraftOutcome.Done;
        await using (var session = await store.BeginAsync(cancellationToken))
        {
            var earlier = errors.IsEmpty ? await session.DecidedByAsync(key, cancellationToken) : null;
            var (stop, update, approver) = await ReadableAsync(session, id, withCrew: decision == ApprovalDecisionKind.Approved, cancellationToken);
            if (update is null)
            {
                return stop!;
            }

            var crewId = update.CrewMemberId;
            if (decision == ApprovalDecisionKind.Rejected && (reason is null || !await session.IsRejectionReasonAsync(reason, cancellationToken)))
            {
                errors.Add(RecordChangeFields.ReasonCode, ChooseRejection);
            }
            else if (reason == ChangeReason.OtherCode && note is null && !errors.Has(RecordChangeFields.Note))
            {
                errors.Add(RecordChangeFields.Note, NoteRequired);
            }

            if (!errors.IsEmpty)
            {
                return RecordChangeResult.Invalid(errors, crewId);
            }

            var state = await session.ReadChangeAsync(update, cancellationToken);
            if (earlier is not null)
            {
                if (earlier.InstanceId != state.Approval?.Id || earlier.DecidedBy != userId || earlier.Decision != decision)
                {
                    return RecordChangeResult.Conflict(RecordChangeCodes.KeyReused, crewId);
                }

                outcome = RecordDraftOutcome.Replayed;
            }
            else if (await DecideAsync(session, state, decision, approver!, input.Version!.Value, reason, note, key, cancellationToken) is { } refused)
            {
                return refused;
            }
        }

        var result = await GetAsync(id, cancellationToken);
        return result.Outcome == RecordDraftOutcome.Done ? result with { Outcome = outcome } : result;
    }

    /// <returns>Null when the decision is saved.</returns>
    private async Task<RecordChangeResult?> DecideAsync(
        IRecordChangeSession session, RecordChangeState state, ApprovalDecisionKind decision, Approver approver, uint version, string? reason, string? note, Guid key,
        CancellationToken cancellationToken)
    {
        var update = state.Update;
        var crewId = update.CrewMemberId;
        RecordChangeResult Refuse(string code) => new(RecordDraftOutcome.Refused, CrewMemberId: crewId, Code: code);
        if (update.CreatedBy == approver.UserId)
        {
            return Refuse(RecordChangeCodes.OwnRequest);
        }

        if (state.Approval is not { } approval)
        {
            return RecordChangeResult.Conflict(RecordChangeCodes.Closed, crewId);
        }

        switch (ApprovalEngine.Check(approval, approval.CurrentLevel, decision, approver, update.CreatedBy))
        {
            case DecisionCheck.Finished:
                return RecordChangeResult.Conflict(RecordChangeCodes.Closed, crewId);
            case not DecisionCheck.Allowed:
                return Refuse(RecordChangeCodes.NotApprover);
        }

        if (version != update.Version)
        {
            return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
        }

        var now = clock.GetUtcNow();
        var today = await TodayAsync(cancellationToken);
        if (decision == ApprovalDecisionKind.Approved)
        {
            if (state.Stale)
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.StaleRecord, crewId);
            }

            if (Failed(state, today) is { } failed)
            {
                return failed;
            }
        }

        session.Add(new ApprovalStepDecision
        {
            ClientId = update.ClientId,
            InstanceId = approval.Id,
            Level = approval.CurrentLevel,
            Decision = decision,
            ReasonCode = reason,
            Note = note,
            DecidedBy = approver.UserId,
            DecidedAt = now,
            IdempotencyKey = key,
        });
        var finished = approval.Record(decision, now);
        var applies = finished && decision == ApprovalDecisionKind.Approved;
        if (applies)
        {
            await ApplyAsync(session, state, approver.UserId, today, now, cancellationToken);
        }
        else if (finished)
        {
            update.Reject(approver.UserId, now);
        }

        if (finished)
        {
            session.NotifyAuthor(update);
        }
        else
        {
            await session.NotifyApproversAsync(update, approval, cancellationToken);
        }

        return await session.CommitChangeAsync(update, recalculate: applies, cancellationToken) ? null : RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
    }

    public async Task<RecordChangeApprovalsView?> ApprovalsAsync(bool decided, CancellationToken cancellationToken)
    {
        if (Missing() is not null)
        {
            return null;
        }

        var approver = await ApproverAsync(cancellationToken);
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var pending = (await store.ApprovalsAsync(approver, decided: false, int.MaxValue, cancellationToken))
            .Where(f => f.AuthorId != approver.UserId && f.Approval.Current is { } step && ApprovalEngine.Fits(step, approver))
            .Select(f =>
            {
                var due = ApprovalEngine.DueAt(f.Approval, calendar);
                return f.Item with { DueAt = due, Overdue = due < now };
            })
            .OrderBy(i => i.DueAt).ThenBy(i => i.Id)
            .ToList();
        return new RecordChangeApprovalsView(
            pending.Count,
            decided ? [.. (await store.ApprovalsAsync(approver, decided: true, MaxDecided, cancellationToken)).Select(f => f.Item)] : pending,
            await store.RejectionReasonsAsync(cancellationToken));
    }

    // ---- The next review ----

    public async Task<RecordChangeResult> SetNextReviewAsync(int crewId, NextReviewInput input, CancellationToken cancellationToken)
    {
        if (new[] { Permissions.CrewRecordsView, Permissions.CrewRecordsEdit }.FirstOrDefault(p => currentUser.UserId is null || !permissions.Has(p)) is { } lacking)
        {
            return new RecordChangeResult(RecordDraftOutcome.Refused, CrewMemberId: crewId, MissingPermission: lacking);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (!await session.LockCrewAsync(crewId, cancellationToken))
        {
            return RecordChangeResult.NotFound;
        }

        var today = await TodayAsync(cancellationToken);
        if (input.Date < today)
        {
            return RecordChangeResult.Invalid(RecordChangeFields.Date, InPast, crewId);
        }

        var review = await session.TrackedReviewAsync(crewId, cancellationToken);
        if (review?.Version != input.Version)
        {
            return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
        }

        if (review is null)
        {
            review = new CrewMedicalReview { ClientId = session.ClientId, CrewMemberId = crewId };
            session.Add(review);
        }

        review.NextReviewOn = input.Date;
        return await session.CommitChangeAsync(null, recalculate: false, cancellationToken)
            ? new RecordChangeResult(RecordDraftOutcome.Done, Review: NextReviewView.Of(review, today), CrewMemberId: crewId)
            : RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, crewId);
    }

    // ---- Shared ----

    /// <summary>One change to the user's own draft, saved, and the draft as it is then.</summary>
    /// <param name="change">Answers why it can't be done, or null.</param>
    private async Task<RecordChangeResult> ChangeDraftAsync(
        int id, CancellationToken cancellationToken, Func<IRecordChangeSession, RecordChangeState, Task<RecordChangeResult?>> change)
    {
        await using (var session = await store.BeginAsync(cancellationToken))
        {
            var (stop, state) = await OwnDraftAsync(session, id, withCrew: false, cancellationToken);
            if (state is null)
            {
                return stop!;
            }

            if (state.Stale)
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.StaleRecord, state.Update.CrewMemberId);
            }

            if (await change(session, state) is { } refused)
            {
                return refused;
            }

            if (!await session.CommitChangeAsync(state.Update, recalculate: false, cancellationToken))
            {
                return RecordChangeResult.Conflict(RecordChangeCodes.StaleVersion, state.Update.CrewMemberId);
            }
        }

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>The user's own draft, locked and loaded, or why it can't be used.</summary>
    private async Task<(RecordChangeResult? Stop, RecordChangeState? State)> OwnDraftAsync(
        IRecordChangeSession session, int id, bool withCrew, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsRequestUpdate) is { } missing)
        {
            return (missing, null);
        }

        if (await session.LockChangeAsync(id, withCrew, cancellationToken) is not { } update)
        {
            return (RecordChangeResult.NotFound, null);
        }

        if (update.CreatedBy != currentUser.UserId)
        {
            return (new RecordChangeResult(RecordDraftOutcome.NotAuthor, CrewMemberId: update.CrewMemberId), null);
        }

        return update.IsDraft
            ? (null, await session.ReadChangeAsync(update, cancellationToken))
            : (RecordChangeResult.Conflict(RecordChangeCodes.Submitted, update.CrewMemberId), null);
    }

    /// <summary>
    /// An update the user may read, locked: a draft only by its author; a submitted one also by who may edit records and by
    /// whoever one of its approval steps names.
    /// </summary>
    private async Task<(RecordChangeResult? Stop, RecordUpdate? Update, Approver? Approver)> ReadableAsync(
        IRecordChangeSession session, int id, bool withCrew, CancellationToken cancellationToken)
    {
        if (await session.LockChangeAsync(id, withCrew, cancellationToken) is not { } update)
        {
            return (RecordChangeResult.NotFound, null, null);
        }

        var approver = await ApproverAsync(cancellationToken);
        var readable = update.CreatedBy == approver.UserId
            || (!update.IsDraft && (permissions.Has(Permissions.CrewRecordsEdit)
                || (await session.ReadChangeAsync(update, cancellationToken)).Approval?.Steps.Any(s => ApprovalEngine.Fits(s, approver)) == true));
        return readable ? (null, update, approver) : (new RecordChangeResult(RecordDraftOutcome.NotAuthor, CrewMemberId: update.CrewMemberId), null, null);
    }

    private async Task<Approver> ApproverAsync(CancellationToken cancellationToken) =>
        new(currentUser.UserId!.Value, await store.RoleCodesAsync(currentUser.UserId!.Value, cancellationToken));

    private bool NeedsApproval(RecordChangeState state) => !permissions.Has(Permissions.CrewRecordsApplyUpdate) || RecordChangeRules.ChangesFitness(state);

    private static RecordChangeResult? Failed(RecordChangeState state, DateOnly today)
    {
        var validation = RecordChangeRules.Validate(state, today);
        return validation.CanCreate
            ? null
            : RecordChangeResult.Conflict(RecordChangeCodes.ValidationFailed, state.Update.CrewMemberId) with { Validation = RecordDraftRules.ViewOf(validation, null, today) };
    }

    /// <summary>With what the crew member's status would be. It changes the loaded rows: nothing may be saved afterwards.</summary>
    private RecordValidationView ValidationOf(RecordChangeState state, DateOnly today)
    {
        var result = RecordChangeRules.Validate(state, today);
        var after = result.CanCreate ? RecordDraftRules.FactsAfterCreating(state.Record, state.Update.CreatedBy ?? currentUser.UserId!.Value, clock.GetUtcNow()) : null;
        return RecordDraftRules.ViewOf(result, after, today);
    }

    private async Task<RecordChangeView> ViewAsync(RecordChangeState state, Approver approver, CancellationToken cancellationToken)
    {
        var update = state.Update;
        var record = state.Record;
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var today = calendar.DateOf(now);
        string? Name(int? userId) => userId is { } user ? state.Names.GetValueOrDefault(user) : null;
        var own = update.CreatedBy == approver.UserId;
        var documentTypes = record.DocumentTypes.ToDictionary(t => t.Id, t => t.Name);
        var decision = state.Decisions.Where(d => d.Decision != ApprovalDecisionKind.Commented).OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).FirstOrDefault();
        var due = state.Approval is { } waiting ? ApprovalEngine.DueAt(waiting, calendar) : null;
        var row = await records.FindAsync(update.CrewMemberId, cancellationToken);
        var review = await records.ReviewAsync(update.CrewMemberId, cancellationToken);
        var subjectType = (state.Subject ?? state.NewCertificate)?.CertificateTypeId;
        var view = new RecordChangeView(
            update.Id,
            update.Version,
            RecordChangeNames.Of(update.Status),
            update.Number,
            RecordChangeNames.Of(update.Type),
            CrewOf(record.Crew),
            new RecordChangeSubjectView(
                state.OfExam ? RecordChangeRules.ExamKind : RecordChangeRules.CertificateKind,
                update.EntryId ?? update.CertificateId,
                state.OfExam ? null : record.Types.FirstOrDefault(t => t.Id == subjectType)?.Name,
                record.Base?.RecordNumber),
            update.ReasonCode,
            state.ReasonName,
            update.NeededBy,
            RecordChangeNames.Of(update.Priority),
            state.Deployment,
            update.ClosesRequest,
            [
                .. (update.IsDraft ? RecordChangeRules.Fields(state) : update.Changes).Select(f => new RecordChangeFieldView(
                    f.Field, f.Current, f.Updated, f.Changed, own && update.IsDraft && RecordChangeRules.IsEditable(state, f.Field))),
            ],
            record.Draft.ClinicId,
            [
                .. record.Files.Select(f => new RecordChangeDocumentView(
                    f.Id, state.NewCertificate?.CrewRecordAttachmentId == f.Id, f.DocumentTypeId, documentTypes[f.DocumentTypeId], f.OriginalFileName, f.ContentType, f.SizeBytes, f.CreatedAt)),
            ],
            update.IsDraft || update.IsPending ? RecordChangeRules.Requirements(state) : [],
            Validation: null,
            update.IsDraft ? NeedsApproval(state) : null,
            (update.IsDraft || update.IsPending) && state.Stale,
            Name(update.CreatedBy),
            update.SubmittedAt,
            update.ClosedAt,
            Name(update.ClosedBy),
            state.Approval is not { } approval ? null : new RecordChangeApprovalView(
                due,
                due < now,
                ApprovalEngine.Check(approval, approval.CurrentLevel, ApprovalDecisionKind.Approved, approver, update.CreatedBy) == DecisionCheck.Allowed,
                update.Status switch { RecordChangeStatus.Applied => "approved", RecordChangeStatus.Rejected => "rejected", _ => null },
                Name(decision?.DecidedBy),
                decision?.DecidedAt,
                decision?.ReasonCode,
                state.RejectionReasonName,
                decision?.Note),
            update.Status == RecordChangeStatus.Applied && state.Approval is not null ? Name(decision?.DecidedBy) : null,
            record.Draft.RecordNumber,
            row is null ? null : CrewRecordRowView.Of(row, today),
            row is null ? null : ReadinessReasons.Of(row.Facts ?? CrewRecordRowView.NoFacts, today),
            review is null ? null : NextReviewView.Of(review, today),
            CanEdit: own && update.IsDraft && permissions.Has(Permissions.CrewRecordsRequestUpdate),
            CanWithdraw: own && update.IsPending);

        // Last: it changes the loaded rows.
        return (update.IsDraft || update.IsPending) && !state.Stale ? view with { Validation = ValidationOf(state, today) } : view;
    }

    private static DraftCrewView CrewOf(DraftCrew crew) => new(crew.Id, crew.EmployeeNumber, $"{crew.FamilyName}, {crew.GivenName}", crew.Rank, crew.Vessel);

    private static RecordChangeSubmittedView SubmittedView(RecordUpdate update) => new(update.Id, update.Number!, RecordChangeNames.Of(update.Status));

    private static async Task<string?> ReasonAsync(IRecordChangeSession session, string? code, FieldErrors errors, CancellationToken cancellationToken)
    {
        var reason = MedicalRequestText.Normalize(code);
        if (reason is not null && await session.IsActiveReasonAsync(reason, cancellationToken))
        {
            return reason;
        }

        errors.Add(RecordChangeFields.ReasonCode, reason is null ? ChooseReason : RecordDraftRules.UnknownChoice);
        return null;
    }

    private static T? Named<T>(string? text, IReadOnlyDictionary<string, T> names, string field, string required, FieldErrors errors)
        where T : struct
    {
        if (!string.IsNullOrWhiteSpace(text) && names.TryGetValue(text.Trim(), out var value))
        {
            return value;
        }

        errors.Add(field, string.IsNullOrWhiteSpace(text) ? required : RecordDraftRules.UnknownChoice);
        return null;
    }

    private static Guid Key(string? text, FieldErrors errors)
    {
        if (Guid.TryParseExact(text?.Trim(), "D", out var key) && key != Guid.Empty)
        {
            return key;
        }

        errors.Add(RecordChangeFields.IdempotencyKey, RecordUpdateService.KeyRequired);
        return Guid.Empty;
    }

    private static void CheckVersion(uint? version, FieldErrors errors)
    {
        if (version is null)
        {
            errors.Add(RecordChangeFields.Version, RecordDraftService.VersionRequired);
        }
    }

    /// <summary>The wizard's names of the fields, where they differ here.</summary>
    private static readonly Dictionary<string, string> CertificateFieldNames = new(StringComparer.Ordinal)
    {
        [RecordDraftFields.TypeCode] = RecordChangeFields.CertificateType,
        [RecordDraftFields.Outcome] = RecordChangeFields.CertificateOutcome,
        [RecordDraftFields.ReplacesCertificateId] = RecordChangeFields.CertificateId,
    };

    private static readonly Dictionary<string, string> ExamFieldNames = new(StringComparer.Ordinal)
    {
        [RecordDraftFields.Outcome] = RecordChangeFields.FitnessOutcome,
        [RecordDraftFields.Notes] = RecordChangeFields.Remarks,
        [RecordDraftFields.ClinicId] = RecordChangeFields.Provider,
        [RecordDraftFields.ExternalProvider] = RecordChangeFields.Provider,
    };

    private static void Take(FieldErrors found, Dictionary<string, string> names, FieldErrors errors)
    {
        foreach (var (field, messages) in found.ToDictionary())
        {
            foreach (var message in messages)
            {
                errors.Add(names.GetValueOrDefault(field, field), message);
            }
        }
    }

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    /// <summary>The first permission the user lacks; signed out counts as lacking it. Everything about an update is clinical.</summary>
    private RecordChangeResult? Missing(string? also = null) =>
        new[] { Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, also }
            .FirstOrDefault(p => p is not null && (currentUser.UserId is null || !permissions.Has(p))) is { } code
            ? new RecordChangeResult(RecordDraftOutcome.Refused, MissingPermission: code)
            : null;
}
