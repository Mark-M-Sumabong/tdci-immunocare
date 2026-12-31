using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>
/// The Create Medical Record wizard's commands (crew-medical-records.md, decisions 7 to 9). Every one is one transaction
/// that locks the draft, and checks again that the user is its author and still holds the permissions. Files are stored
/// before their row and removed after it, so a failure never leaves a row without its file.
/// TODO(ocr): nothing reads the files; the author types the certificate's details.
/// </summary>
public sealed class RecordDraftService(
    IRecordDraftStore store,
    IFileStorage storage,
    IAttachmentScanner scanner,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRecordDrafts
{
    public const string UnknownMode = "Use create, update or certificates.";
    public const string ChooseCrew = "Choose the crew member.";
    public const string NoCurrentRecord = "This crew member has no current record to update.";
    public const string UnknownStep = "This draft has no such step.";
    public const string VersionRequired = "Send the version you are looking at.";
    public const string RequestNotAvailable = "Choose a finalized request of this crew member.";
    public const string TooManyFiles = "A record can have at most 20 files.";
    public const string ConfirmationRequired = "Confirm that the information is accurate and complete.";
    public const string NotThisUpdateRequest = "This isn't an update request of this crew member.";

    // ---- The draft ----

    public async Task<RecordDraftResult> StartAsync(RecordDraftStartInput input, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        var errors = new FieldErrors();
        var mode = input.Mode?.Trim().ToLowerInvariant();
        if (mode is null || !RecordDraftModes.All.Contains(mode))
        {
            errors.Add(RecordDraftFields.Mode, UnknownMode);
        }

        if (input.CrewId is null)
        {
            errors.Add(RecordDraftFields.CrewId, ChooseCrew);
        }

        if (!errors.IsEmpty)
        {
            return RecordDraftResult.Invalid(errors);
        }

        if (mode != RecordDraftModes.Certificates && !CanEdit)
        {
            return NeedsEdit();
        }

        var (crewId, userId) = (input.CrewId!.Value, currentUser.UserId!.Value);
        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.CrewAsync(crewId, cancellationToken) is not { IsActive: true } crew)
        {
            return RecordDraftResult.NotFound;
        }

        if (await session.OpenDraftAsync(crewId, userId, mode!, cancellationToken) is not { } draftId)
        {
            var draft = new MedicalRecordEntry
            {
                ClientId = session.ClientId,
                CrewMemberId = crewId,
                Kind = mode == RecordDraftModes.Certificates ? RecordEntryKind.CertificateFiling : RecordEntryKind.MedicalRecord,
                Source = RecordEntrySource.Manual,
                StartVesselId = crew.Vessel?.Id,
            };
            if (mode == RecordDraftModes.Certificates)
            {
                draft.Coverage = [RecordCoverage.Certificates];
            }
            else if (mode == RecordDraftModes.Update)
            {
                if (await session.CurrentRecordAsync(crewId, input.EntryId, cancellationToken) is not { } current)
                {
                    return RecordDraftResult.Invalid(RecordDraftFields.EntryId, NoCurrentRecord, crewId);
                }

                CopyTo(draft, current);
            }

            session.Add(draft);
            await session.SaveAsync(cancellationToken);
            draftId = draft.Id;
        }

        // Read before the commit, in the same transaction; the author is the only one who can change it.
        await session.LockAsync(draftId, withCrew: false, cancellationToken);
        var view = RecordDraftRules.ViewOf(await session.ReadAsync(draftId, cancellationToken), await TodayAsync(cancellationToken));
        return await session.CommitAsync(null, recalculate: false, cancellationToken)
            ? new RecordDraftResult(RecordDraftOutcome.Done, view, CrewMemberId: crewId)
            : RecordDraftResult.Conflict(RecordDraftCodes.StaleVersion, crewId);
    }

    public async Task<RecordDraftResult> GetAsync(int draftId, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, state) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        return stop ?? Done(state!, await TodayAsync(cancellationToken));
    }

    public async Task<RecordDraftResult> SaveStepAsync(int draftId, RecordDraftStepInput input, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, opened) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        var draft = state.Draft;
        var crewId = draft.CrewMemberId;
        var step = input.Step?.Trim().ToLowerInvariant();
        var errors = new FieldErrors();
        if (step is null || !RecordDraftSteps.All.Contains(step)
            || (draft.Kind == RecordEntryKind.CertificateFiling && step is RecordDraftSteps.Crew or RecordDraftSteps.Details))
        {
            errors.Add(RecordDraftFields.Step, UnknownStep);
        }

        if (input.Version is null)
        {
            errors.Add(RecordDraftFields.Version, VersionRequired);
        }

        if (!errors.IsEmpty)
        {
            return RecordDraftResult.Invalid(errors, crewId);
        }

        if (input.Version != draft.Version)
        {
            return RecordDraftResult.Conflict(RecordDraftCodes.StaleVersion, crewId);
        }

        var today = await TodayAsync(cancellationToken);
        var values = input.Values ?? new RecordDraftValues();
        switch (step)
        {
            case RecordDraftSteps.Crew:
                RecordDraftRules.ApplyCrewStep(draft, values, input.Complete, errors);
                break;
            case RecordDraftSteps.Details:
                if (await SaveDetailsAsync(session, state, values, today, input.Complete, errors, cancellationToken) is { } conflict)
                {
                    return conflict;
                }

                break;
            case RecordDraftSteps.Certificates:
                var withdrawals = RecordDraftRules.CheckCertificatesStep(state, values, input.Complete, errors);
                if (errors.IsEmpty)
                {
                    PlanWithdrawals(session, state, withdrawals);
                }

                break;
            default:
                draft.NoIncidentsDeclared = values.NoIncidentsDeclared == true && draft.Coverage.Contains(RecordCoverage.HospitalizationIncident);
                break;
        }

        return errors.IsEmpty ? await SavedAsync(session, state, today, cancellationToken) : RecordDraftResult.Invalid(errors, crewId);
    }

    public async Task<RecordDraftResult> DiscardAsync(int draftId, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, opened) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        var crewId = state.Draft.CrewMemberId;
        state.Withdrawals.ForEach(session.Remove);
        state.Certificates.ForEach(session.Remove);
        state.Files.ForEach(session.Remove);
        session.Remove(state.Draft);
        if (!await session.CommitAsync(null, recalculate: false, cancellationToken))
        {
            return RecordDraftResult.Conflict(RecordDraftCodes.StaleVersion, crewId);
        }

        foreach (var file in state.Files)
        {
            await storage.TryDeleteAsync(file.StorageKey, CancellationToken.None);
        }

        return new RecordDraftResult(RecordDraftOutcome.Done, CrewMemberId: crewId);
    }

    // ---- Certificates ----

    public Task<RecordDraftResult> AddCertificateAsync(int draftId, RecordCertificateInput input, CancellationToken cancellationToken) =>
        SaveCertificateAsync(draftId, null, input, cancellationToken);

    public Task<RecordDraftResult> ChangeCertificateAsync(int draftId, int certificateId, RecordCertificateInput input, CancellationToken cancellationToken) =>
        SaveCertificateAsync(draftId, certificateId, input, cancellationToken);

    public async Task<RecordDraftResult> RemoveCertificateAsync(int draftId, int certificateId, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, opened) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        if (state.Certificates.Find(c => c.Id == certificateId) is not { } certificate)
        {
            return RecordDraftResult.NotFound;
        }

        session.Remove(certificate);
        state.Certificates.Remove(certificate);
        var file = state.Files.Find(f => f.Id == certificate.CrewRecordAttachmentId);
        return await SavedAsync(session, state, await TodayAsync(cancellationToken), cancellationToken, removed: file);
    }

    private async Task<RecordDraftResult> SaveCertificateAsync(int draftId, int? certificateId, RecordCertificateInput input, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, opened) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        var crewId = state.Draft.CrewMemberId;
        if (!CanEdit && !string.IsNullOrWhiteSpace(input.ReplacesCertificateId))
        {
            // Naming the certificate to replace corrects a record, whatever the dates. A newer one takes over by itself.
            return NeedsEdit(crewId);
        }

        var today = await TodayAsync(cancellationToken);
        var errors = new FieldErrors();
        CrewCertificate certificate;
        CrewCertificate? retyped = null;
        var removeFile = false;
        if (certificateId is { } id)
        {
            if (state.Certificates.Find(c => c.Id == id) is not { } existing)
            {
                return RecordDraftResult.NotFound;
            }

            certificate = existing;
            if (!uint.TryParse(input.Version, NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            {
                errors.Add(RecordDraftFields.Version, VersionRequired);
            }
            else if (version != certificate.Version)
            {
                return RecordDraftResult.Conflict(RecordDraftCodes.StaleVersion, crewId);
            }

            if (!string.IsNullOrEmpty(input.RemoveFile) && !bool.TryParse(input.RemoveFile, out removeFile))
            {
                errors.Add(RecordDraftFields.RemoveFile, AttachmentMessages.TrueOrFalse);
            }

            if (RecordDraftRules.TypeOf(state, input) is { } chosen && chosen.Id != existing.CertificateTypeId)
            {
                // A certificate's type is part of its key, so another type is another certificate, with the same file.
                retyped = existing;
                state.Certificates.Remove(existing);
                certificate = new CrewCertificate
                {
                    ClientId = state.Draft.ClientId, CrewMemberId = crewId, EntryId = draftId, Entry = state.Draft, CrewRecordAttachmentId = existing.CrewRecordAttachmentId,
                };
            }
        }
        else
        {
            certificate = new CrewCertificate { ClientId = state.Draft.ClientId, CrewMemberId = crewId, EntryId = draftId, Entry = state.Draft };
        }

        RecordDraftRules.ApplyCertificate(state, certificate, certificateId is not null, input, today, errors);
        if (!errors.IsEmpty)
        {
            return RecordDraftResult.Invalid(errors, crewId);
        }

        var earlierFile = state.Files.Find(f => f.Id == certificate.CrewRecordAttachmentId);
        if (certificateId is null && input.Content is null && state.Certificates.Exists(c => c.CrewRecordAttachmentId is null && RecordDraftRules.IsSameCertificate(c, certificate)))
        {
            return Done(state, today);
        }

        var typeCode = RecordDraftRules.DocumentTypeCodeOf(state.Types.Single(t => t.Id == certificate.CertificateTypeId).Code);
        var documentType = state.DocumentTypes.FirstOrDefault(t => t.Code == typeCode) ?? state.DocumentTypes.FirstOrDefault(t => t.Code == StandardDocumentTypes.OtherCode)
            ?? throw new InvalidOperationException("The client's standard document types are missing.");
        if (earlierFile is not null)
        {
            // The certificate may have another type now.
            earlierFile.DocumentTypeId = documentType.Id;
        }

        CrewRecordAttachment? file = null;
        if (input.Content is { } content)
        {
            var (refused, checkedFile) = await CheckFileAsync(session, state, content, input.FileName, documentType.Id, null, earlierFile, cancellationToken);
            if (refused is not null)
            {
                return refused;
            }

            file = checkedFile;
        }

        if (retyped is not null)
        {
            session.Remove(retyped);
        }

        if (certificateId is null || retyped is not null)
        {
            session.Add(certificate);
            state.Certificates.Add(certificate);
        }

        if (file is not null)
        {
            return await StoredAsync(session, state, file, input.Content!, certificate, removed: earlierFile, today, cancellationToken);
        }

        // The same file again, or none: what is there stays, unless it is taken away.
        if (removeFile && input.Content is null)
        {
            certificate.CrewRecordAttachmentId = null;
            return await SavedAsync(session, state, today, cancellationToken, removed: earlierFile);
        }

        return await SavedAsync(session, state, today, cancellationToken);
    }

    // ---- Supporting files ----

    public async Task<RecordDraftResult> AddAttachmentAsync(int draftId, RecordAttachmentInput input, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, opened) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        var crewId = state.Draft.CrewMemberId;
        var errors = new FieldErrors();
        var coverage = RecordDraftRules.Choice<RecordCoverage>(input.Coverage, RecordDraftFields.Coverage, errors);
        if (!errors.IsEmpty)
        {
            return RecordDraftResult.Invalid(errors, crewId, AttachmentErrorCodes.Invalid);
        }

        var hasType = int.TryParse(input.DocumentTypeId, NumberStyles.None, CultureInfo.InvariantCulture, out var typeId);
        if (!hasType || state.DocumentTypes.All(t => t.Id != typeId || !t.IsActive))
        {
            return RecordDraftResult.Invalid(
                AttachmentFields.DocumentTypeId,
                string.IsNullOrEmpty(input.DocumentTypeId) ? AttachmentMessages.ChooseDocumentType : AttachmentMessages.DocumentTypeUnavailable,
                crewId,
                AttachmentErrorCodes.DocumentType);
        }

        var (refused, file) = await CheckFileAsync(session, state, input.Content, input.FileName, typeId, coverage, replaced: null, cancellationToken);
        return refused ?? await StoredAsync(session, state, file!, input.Content!, null, removed: null, await TodayAsync(cancellationToken), cancellationToken);
    }

    public async Task<RecordDraftResult> RemoveAttachmentAsync(int draftId, int attachmentId, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, opened) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        // A certificate's file goes with its certificate.
        return state.Files.Find(f => f.Id == attachmentId) is { } file && state.Certificates.TrueForAll(c => c.CrewRecordAttachmentId != attachmentId)
            ? await SavedAsync(session, state, await TodayAsync(cancellationToken), cancellationToken, removed: file)
            : RecordDraftResult.NotFound;
    }

    // ---- Validate and create ----

    public async Task<RecordDraftResult> ValidateAsync(int draftId, CancellationToken cancellationToken)
    {
        // Never committed: the rows below are changed only to work out what creating the record would give.
        await using var session = await store.BeginAsync(cancellationToken);
        var (stop, opened) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        if (Outdated(state) is { } outdated)
        {
            return outdated;
        }

        var now = clock.GetUtcNow();
        var today = await TodayAsync(cancellationToken);
        var result = RecordDraftRules.Validate(state, today);
        var after = result.CanCreate ? RecordDraftRules.FactsAfterCreating(state, currentUser.UserId!.Value, now) : null;
        return new RecordDraftResult(RecordDraftOutcome.Done, Validation: RecordDraftRules.ViewOf(result, after, today), CrewMemberId: state.Draft.CrewMemberId);
    }

    public async Task<RecordDraftResult> CreateAsync(int draftId, RecordCreateInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        var errors = new FieldErrors();
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            errors.Add(RecordDraftFields.IdempotencyKey, RecordUpdateService.KeyRequired);
        }

        if (input.Version is null)
        {
            errors.Add(RecordDraftFields.Version, VersionRequired);
        }

        if (input.Confirmed != true)
        {
            errors.Add(RecordDraftFields.Confirmed, ConfirmationRequired);
        }

        var notes = RecordDraftRules.Text(input.Notes, MedicalRecordEntry.NotesMaxLength, RecordDraftFields.Notes, errors);
        await using var session = await store.BeginAsync(cancellationToken);
        if (!errors.IsEmpty)
        {
            // Someone else's draft is a 404, whatever else was wrong with the call.
            var (hidden, own) = await OpenAsync(session, draftId, withCrew: false, cancellationToken);
            return own is null ? hidden! : RecordDraftResult.Invalid(errors, own.Draft.CrewMemberId);
        }

        var userId = currentUser.UserId!.Value;
        if (await session.ByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.Id == draftId && earlier.ConfirmedBy == userId
                ? new RecordDraftResult(RecordDraftOutcome.Replayed, Created: CreatedView(earlier), CrewMemberId: earlier.CrewMemberId)
                : new RecordDraftResult(RecordDraftOutcome.Conflict, Code: RecordDraftCodes.KeyReused);
        }

        var (stop, opened) = await OpenAsync(session, draftId, withCrew: true, cancellationToken);
        if (opened is not { } state)
        {
            return stop!;
        }

        var draft = state.Draft;
        var crewId = draft.CrewMemberId;
        if (input.FulfilUpdateRequestId is not null && !CanEdit)
        {
            // Closing an update request is an editor's, as on the hub.
            return NeedsEdit(crewId);
        }

        if (input.Version != draft.Version)
        {
            return RecordDraftResult.Conflict(RecordDraftCodes.StaleVersion, crewId);
        }

        if (Outdated(state) is { } outdated)
        {
            return outdated;
        }

        var now = clock.GetUtcNow();
        var today = await TodayAsync(cancellationToken);
        var validation = RecordDraftRules.Validate(state, today);
        if (!validation.CanCreate)
        {
            return RecordDraftResult.Conflict(RecordDraftCodes.ValidationFailed, crewId) with { Validation = RecordDraftRules.ViewOf(validation, null, today) };
        }

        RecordUpdateRequest? update = null;
        if (input.FulfilUpdateRequestId is { } updateId)
        {
            update = await session.UpdateRequestAsync(updateId, cancellationToken);
            if (update?.CrewMemberId != crewId)
            {
                return RecordDraftResult.Invalid(RecordDraftFields.FulfilUpdateRequestId, NotThisUpdateRequest, crewId);
            }

            if (!update.IsOpen)
            {
                return RecordDraftResult.Conflict(RecordDraftCodes.UpdateRequestClosed, crewId);
            }
        }

        if (state.Base is { } current)
        {
            // Saved first: only one active record per medical request, and an update keeps the request.
            draft.Supersede(current);
            await session.SaveAsync(cancellationToken);
        }

        RecordDraftRules.Create(state, await session.NextNumberAsync(today.Year, cancellationToken), userId, now, key, notes);
        state.Withdrawals.ForEach(session.Remove);
        update?.Fulfil(userId, now, draft.Id);
        return await session.CommitAsync(draft, recalculate: true, cancellationToken)
            ? new RecordDraftResult(RecordDraftOutcome.Done, Created: CreatedView(draft), CrewMemberId: crewId)
            : RecordDraftResult.Conflict(RecordDraftCodes.StaleVersion, crewId);
    }

    // ---- Lookups ----

    public async Task<RecordWizardOptionsView> OptionsAsync(CancellationToken cancellationToken)
    {
        var (types, clinics, documentTypes, rule) = await store.OptionsAsync(cancellationToken);
        WizardValidityView Validity(RecordPurpose? purpose) => new(purpose?.ToString(), rule(purpose).DefaultMonths, rule(purpose).MaxMonths);
        return new RecordWizardOptionsView(
            Enum.GetNames<RecordPurpose>(),
            Enum.GetNames<RecordCoverage>(),
            Enum.GetNames<FitnessOutcome>(),
            [.. types.Select(t => new WizardCertificateTypeView(
                t.Code, t.Name, t.NeedsExpiry, t.NeedsOutcome, t.AllowsSeveral, t.UsesClearanceValidity, t.DefaultMonths, t.MaxMonths))],
            [Validity(null), .. Enum.GetValues<RecordPurpose>().Select(p => Validity(p))],
            clinics,
            [.. documentTypes.Select(t => new WizardDocumentTypeView(t.Id, t.Code, t.Name, t.Sensitivity))],
            WithdrawalReasons.Choices,
            CrewRecordAttachment.MaxPerRecord,
            AttachmentRules.MaxFileBytes);
    }

    public async Task<IReadOnlyList<LinkableRequestView>> LinkableRequestsAsync(int crewId, string? text, CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId && permissions.Has(Permissions.MedicalRequestsView)
            ? await store.LinkableRequestsAsync(crewId, MedicalRequestText.Normalize(text), RequestScopeViewer.From(userId, permissions), cancellationToken)
            : [];

    // ---- Shared ----

    /// <summary>The draft, locked and loaded, or why it can't be used.</summary>
    private async Task<(RecordDraftResult? Stop, RecordDraftState? State)> OpenAsync(
        IRecordDraftSession session, int draftId, bool withCrew, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return (missing, null);
        }

        if (await session.LockAsync(draftId, withCrew, cancellationToken) is not { } owner)
        {
            return (RecordDraftResult.NotFound, null);
        }

        if (owner.AuthorId != currentUser.UserId)
        {
            return (new RecordDraftResult(RecordDraftOutcome.NotAuthor, CrewMemberId: owner.CrewMemberId), null);
        }

        if (!owner.IsDraft)
        {
            return (Exists(new ExistingRecord(owner.EntryId, owner.RecordNumber!), owner.CrewMemberId), null);
        }

        // Someone who may only upload certificates now can still have an older draft of a whole record.
        var state = await session.ReadAsync(draftId, cancellationToken);
        return state.Draft.Kind == RecordEntryKind.CertificateFiling || CanEdit ? (null, state) : (NeedsEdit(owner.CrewMemberId), null);
    }

    private async Task<RecordDraftResult?> SaveDetailsAsync(
        IRecordDraftSession session, RecordDraftState state, RecordDraftValues values, DateOnly today, bool complete, FieldErrors errors, CancellationToken cancellationToken)
    {
        var draft = state.Draft;
        var keepsRequest = state.Base?.MedicalRequestId is not null;
        LinkedRequestFacts? request = null;
        if (!keepsRequest && values.MedicalRequestId is { } requestId)
        {
            var viewer = RequestScopeViewer.From(currentUser.UserId!.Value, permissions);
            request = permissions.Has(Permissions.MedicalRequestsView)
                ? await session.RequestAsync(requestId, draft.CrewMemberId, viewer, cancellationToken)
                : null;
            if (request is null)
            {
                errors.Add(RecordDraftFields.MedicalRequestId, RequestNotAvailable);
                return null;
            }

            if (RecordDraftRules.RecordOfRequest(state, requestId) is { } existing)
            {
                return Exists(existing, draft.CrewMemberId);
            }
        }

        var clinicName = values.ClinicId is { } clinicId ? await session.OfferedClinicAsync(clinicId, cancellationToken) : null;
        var clinicOffered = clinicName is not null || values.ClinicId == draft.ClinicId;
        var earlierClinic = draft.ClinicId;
        RecordDraftRules.ApplyDetailsStep(draft, values, request, keepsRequest, clinicOffered, today, complete, errors);

        // The answer's names of what was just chosen.
        state.RequestNumber = request?.Number ?? state.RequestNumber;
        state.ClinicName = request is not null ? request.ClinicName : draft.ClinicId == earlierClinic ? state.ClinicName : clinicName;
        return null;
    }

    private static void PlanWithdrawals(IRecordDraftSession session, RecordDraftState state, IReadOnlyList<(int CertificateId, string Reason)> planned)
    {
        foreach (var dropped in state.Withdrawals.Where(w => planned.All(p => p.CertificateId != w.CertificateId)).ToList())
        {
            session.Remove(dropped);
            state.Withdrawals.Remove(dropped);
        }

        foreach (var (certificateId, reason) in planned)
        {
            if (state.Withdrawals.Find(w => w.CertificateId == certificateId) is { } existing)
            {
                existing.Reason = reason;
                continue;
            }

            var withdrawal = new CrewCertificateWithdrawal
            {
                ClientId = state.Draft.ClientId,
                CrewMemberId = state.Draft.CrewMemberId,
                EntryId = state.Draft.Id,
                CertificateId = certificateId,
                Reason = reason,
            };
            session.Add(withdrawal);
            state.Withdrawals.Add(withdrawal);
        }
    }

    /// <summary>
    /// Step 4's checks of an uploaded file (type, size, content, scanning), the record's limit, and the same content twice.
    /// Null and null when it is the very file being replaced.
    /// </summary>
    private async Task<(RecordDraftResult? Refused, CrewRecordAttachment? File)> CheckFileAsync(
        IRecordDraftSession session, RecordDraftState state, Stream? content, string? fileName, int documentTypeId, RecordCoverage? coverage,
        CrewRecordAttachment? replaced, CancellationToken cancellationToken)
    {
        var crewId = state.Draft.CrewMemberId;
        RecordDraftResult Refuse(AttachmentResult error) => new(RecordDraftOutcome.Invalid, CrewMemberId: crewId, Code: error.Code, Errors: error.Errors);
        if (UploadChecks.Size(content) is { } sizeError)
        {
            return (Refuse(sizeError), null);
        }

        if (state.Files.Count - (replaced is null ? 0 : 1) >= CrewRecordAttachment.MaxPerRecord)
        {
            return (RecordDraftResult.Invalid(AttachmentFields.File, TooManyFiles, crewId, AttachmentErrorCodes.TooManyFiles), null);
        }

        var (fileError, inspected, kind, contentType) = await UploadChecks.ContentAsync(content!, scanner, cancellationToken);
        if (fileError is not null)
        {
            return (Refuse(fileError), null);
        }

        if (replaced?.Sha256 == inspected!.Sha256)
        {
            return (null, null);
        }

        if (state.Files.Exists(f => f.Sha256 == inspected.Sha256))
        {
            return (RecordDraftResult.Invalid(AttachmentFields.File, AttachmentMessages.FileDuplicate, crewId, AttachmentErrorCodes.FileDuplicate), null);
        }

        return (null, new CrewRecordAttachment
        {
            ClientId = session.ClientId,
            CrewMemberId = crewId,
            EntryId = state.Draft.Id,
            Entry = state.Draft,
            DocumentTypeId = documentTypeId,
            Coverage = coverage,
            OriginalFileName = AttachmentFileName.Clean(fileName, kind!.Value),
            ContentType = contentType!,
            SizeBytes = inspected.Length,
            Sha256 = inspected.Sha256,
            StorageKey = StorageKeys.New(session.ClientId, clock.GetUtcNow()),
        });
    }

    /// <summary>Stores the file, then saves its row; whatever goes wrong, the stored file is removed again.</summary>
    private async Task<RecordDraftResult> StoredAsync(
        IRecordDraftSession session, RecordDraftState state, CrewRecordAttachment file, Stream content, CrewCertificate? certificate,
        CrewRecordAttachment? removed, DateOnly today, CancellationToken cancellationToken)
    {
        await storage.SaveAsync(file.StorageKey, content, cancellationToken);
        var saved = false;
        try
        {
            session.Add(file);
            state.Files.Add(file);
            await session.SaveAsync(cancellationToken);
            if (certificate is not null)
            {
                certificate.CrewRecordAttachmentId = file.Id;
            }

            var result = await SavedAsync(session, state, today, cancellationToken, removed);
            saved = result.Outcome == RecordDraftOutcome.Done;
            return result;
        }
        finally
        {
            if (!saved)
            {
                await storage.TryDeleteAsync(file.StorageKey, CancellationToken.None);
            }
        }
    }

    /// <summary>Saves the change and answers the draft as it is now.</summary>
    /// <param name="removed">A file that goes: its row in this transaction, its content after it.</param>
    private async Task<RecordDraftResult> SavedAsync(
        IRecordDraftSession session, RecordDraftState state, DateOnly today, CancellationToken cancellationToken, CrewRecordAttachment? removed = null)
    {
        if (removed is not null)
        {
            session.Remove(removed);
            state.Files.Remove(removed);
        }

        if (!await session.CommitAsync(state.Draft, recalculate: false, cancellationToken))
        {
            return RecordDraftResult.Conflict(RecordDraftCodes.StaleVersion, state.Draft.CrewMemberId);
        }

        if (removed is not null)
        {
            await storage.TryDeleteAsync(removed.StorageKey, CancellationToken.None);
        }

        return Done(state, today);
    }

    /// <summary>A draft that can't be created any more: its base was superseded, or its request got a record.</summary>
    private static RecordDraftResult? Outdated(RecordDraftState state) =>
        state.Base is { Status: not RecordEntryStatus.Active }
            ? RecordDraftResult.Conflict(RecordDraftCodes.StaleRecord, state.Draft.CrewMemberId)
            : RecordDraftRules.RecordOfRequest(state, state.Draft.MedicalRequestId) is { } existing
                ? Exists(existing, state.Draft.CrewMemberId)
                : null;

    private static RecordDraftResult Exists(ExistingRecord record, int crewId) =>
        RecordDraftResult.Conflict(RecordDraftCodes.RecordExists, crewId) with { Existing = record };

    private static RecordDraftResult Done(RecordDraftState state, DateOnly today) =>
        new(RecordDraftOutcome.Done, RecordDraftRules.ViewOf(state, today), CrewMemberId: state.Draft.CrewMemberId);

    private static RecordCreatedView CreatedView(MedicalRecordEntry entry) => new(entry.Id, entry.RecordNumber!, entry.CrewMemberId, entry.ConfirmedAt!.Value);

    /// <summary>Update Record starts with everything the current record says; its certificates and files stay where they are.</summary>
    private static void CopyTo(MedicalRecordEntry draft, MedicalRecordEntry current)
    {
        draft.SupersedesEntryId = current.Id;
        draft.Purpose = current.Purpose;
        draft.PurposeOtherText = current.PurposeOtherText;
        draft.Coverage = [.. current.Coverage];
        draft.CoverageOtherText = current.CoverageOtherText;
        draft.NoIncidentsDeclared = current.NoIncidentsDeclared;
        draft.ExamDate = current.ExamDate;
        draft.ClinicId = current.ClinicId;
        draft.ExternalProvider = current.ExternalProvider;
        draft.PhysicianName = current.PhysicianName;
        draft.PhysicianLicense = current.PhysicianLicense;
        draft.Outcome = current.Outcome;
        draft.DecidesStatus = current.DecidesStatus;
        draft.RestrictionSummary = current.RestrictionSummary;
        draft.Notes = current.Notes;
        draft.MedicalRequestId = current.MedicalRequestId;
    }

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    private bool CanEdit => permissions.Has(Permissions.CrewRecordsEdit);

    private static RecordDraftResult NeedsEdit(int? crewId = null) =>
        new(RecordDraftOutcome.Refused, CrewMemberId: crewId, MissingPermission: Permissions.CrewRecordsEdit);

    /// <summary>
    /// The first permission the user lacks; signed out counts as lacking it. Every draft needs these; one that isn't only
    /// certificates also needs <see cref="CanEdit"/>.
    /// </summary>
    private RecordDraftResult? Missing() =>
        new[] { Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical }
            .FirstOrDefault(p => currentUser.UserId is null || !permissions.Has(p)) is { } code
            ? new RecordDraftResult(RecordDraftOutcome.Refused, MissingPermission: code)
            : CanEdit || permissions.Has(Permissions.CrewRecordsUploadCertificate) ? null : NeedsEdit();
}
