using System.Globalization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>
/// The wizard's rules (crew-medical-records.md, decisions 7 and 8): what each step accepts, the certificate form, the
/// validation of the whole draft and what creating it changes. Pure: the service loads, calls these and saves.
/// </summary>
public static class RecordDraftRules
{
    public const string ChoosePurpose = "Choose the purpose of the record.";
    public const string Specify = "Say what it is.";
    public const string ChooseCoverage = "Choose at least one item.";
    public const string UnknownChoice = "This choice is not available.";
    public const string ExamDateRequired = "Enter the exam date.";
    public const string InFuture = "The date can't be in the future.";
    public const string ChooseClinic = "Choose a clinic, or enter the external provider.";
    public const string OneProvider = "Choose a clinic or enter an external provider, not both.";
    public const string ChooseOutcome = "Choose the fitness outcome.";
    public const string RestrictionRequired = "Summarize the restrictions.";
    public const string RestrictionNotApplicable = "Only Fit with Restrictions has a restriction summary.";
    public const string NameForLicense = "Enter the physician's name too.";
    public const string AddCertificate = "Add at least one certificate.";
    public const string ChooseType = "Choose the certificate type.";
    public const string IssuerRequired = "Enter who issued it.";
    public const string IssuedOnRequired = "Enter the issue date.";
    public const string NotADate = "Enter a date.";
    public const string BeforeIssue = "The expiry date can't be before the issue date.";
    public const string NotInUse = "This certificate is not in use any more.";
    public const string OtherType = "A certificate can only replace one of the same type.";
    public const string AlreadyReplaced = "Another certificate of this record already replaces it.";
    public const string ReplacedAndWithdrawn = "This certificate can't be both replaced and withdrawn.";
    public const string WithdrawOnlyWhenUpdating = "Certificates can only be withdrawn when a record is updated.";

    public static string TooLong(int length) => $"Use at most {length} characters.";

    // ---- The steps ----

    /// <summary>Step 1.</summary>
    /// <param name="complete">False for Save as Draft.</param>
    public static void ApplyCrewStep(MedicalRecordEntry draft, RecordDraftValues values, bool complete, FieldErrors errors)
    {
        var purpose = Choice<RecordPurpose>(values.Purpose, RecordDraftFields.Purpose, errors);
        if (purpose is null && complete && !errors.Has(RecordDraftFields.Purpose))
        {
            errors.Add(RecordDraftFields.Purpose, ChoosePurpose);
        }

        var purposeOther = OtherText(purpose == RecordPurpose.Other, values.PurposeOtherText, RecordDraftFields.PurposeOtherText, complete, errors);
        var coverage = (values.Coverage ?? []).Select(c => Choice<RecordCoverage>(c, RecordDraftFields.Coverage, errors)).OfType<RecordCoverage>().Distinct().Order().ToList();
        if (coverage.Count == 0 && complete && !errors.Has(RecordDraftFields.Coverage))
        {
            errors.Add(RecordDraftFields.Coverage, ChooseCoverage);
        }

        var coverageOther = OtherText(coverage.Contains(RecordCoverage.Other), values.CoverageOtherText, RecordDraftFields.CoverageOtherText, complete, errors);
        if (!errors.IsEmpty)
        {
            return;
        }

        draft.Purpose = purpose;
        draft.PurposeOtherText = purposeOther;
        if (!draft.Coverage.SequenceEqual(coverage))
        {
            draft.Coverage = coverage;
        }

        draft.CoverageOtherText = coverageOther;
        draft.NoIncidentsDeclared &= coverage.Contains(RecordCoverage.HospitalizationIncident);
    }

    /// <summary>
    /// Step 2. With a linked request, its exam date, clinic, outcome and restrictions are taken over and whatever was sent
    /// for them is ignored.
    /// </summary>
    /// <param name="request">The request just linked; null when there is none, or when an update keeps its record's.</param>
    /// <param name="clinicOffered">Whether the clinic sent can be chosen, or was chosen already.</param>
    public static void ApplyDetailsStep(
        MedicalRecordEntry draft, RecordDraftValues values, LinkedRequestFacts? request, bool keepsRequest, bool clinicOffered, DateOnly today, bool complete, FieldErrors errors)
    {
        var physician = Text(values.PhysicianName, MedicalRecordEntry.PhysicianMaxLength, RecordDraftFields.PhysicianName, errors);
        var license = Text(values.PhysicianLicense, MedicalRecordEntry.LicenseMaxLength, RecordDraftFields.PhysicianLicense, errors);
        if (license is not null && physician is null && complete && !errors.Has(RecordDraftFields.PhysicianName))
        {
            errors.Add(RecordDraftFields.PhysicianName, NameForLicense);
        }

        var notes = Text(values.Notes, MedicalRecordEntry.NotesMaxLength, RecordDraftFields.Notes, errors);
        if (keepsRequest || request is not null)
        {
            if (!errors.IsEmpty)
            {
                return;
            }

            if (request is not null)
            {
                draft.MedicalRequestId = request.Id;
                draft.ExamDate = request.ExamDate;
                draft.ClinicId = request.ClinicId;
                draft.ExternalProvider = null;
                draft.Outcome = request.Outcome;
                draft.RestrictionSummary = request.RestrictionSummary;
                draft.DecidesStatus = request.DecidesStatus;
            }
        }
        else
        {
            var provider = Text(values.ExternalProvider, MedicalRecordEntry.ProviderMaxLength, RecordDraftFields.ExternalProvider, errors);
            var outcome = Choice<FitnessOutcome>(values.Outcome, RecordDraftFields.Outcome, errors);
            var restrictions = Text(values.RestrictionSummary, MedicalRecordEntry.RestrictionSummaryMaxLength, RecordDraftFields.RestrictionSummary, errors);
            if (values.ExamDate > today)
            {
                errors.Add(RecordDraftFields.ExamDate, InFuture);
            }

            if (values.ClinicId is not null && !clinicOffered)
            {
                errors.Add(RecordDraftFields.ClinicId, UnknownChoice);
            }
            else if (values.ClinicId is not null && provider is not null)
            {
                errors.Add(RecordDraftFields.ExternalProvider, OneProvider);
            }

            var restricted = outcome is { } chosen && RecordOutcomes.NeedsRestrictions(chosen);
            if (restrictions is not null && outcome is not null && !restricted)
            {
                errors.Add(RecordDraftFields.RestrictionSummary, RestrictionNotApplicable);
            }

            if (complete)
            {
                if (values.ExamDate is null)
                {
                    errors.Add(RecordDraftFields.ExamDate, ExamDateRequired);
                }

                if (values.ClinicId is null && provider is null && !errors.Has(RecordDraftFields.ExternalProvider))
                {
                    errors.Add(RecordDraftFields.ClinicId, ChooseClinic);
                }

                if (outcome is null && !errors.Has(RecordDraftFields.Outcome))
                {
                    errors.Add(RecordDraftFields.Outcome, ChooseOutcome);
                }

                if (restricted && restrictions is null && !errors.Has(RecordDraftFields.RestrictionSummary))
                {
                    errors.Add(RecordDraftFields.RestrictionSummary, RestrictionRequired);
                }
            }

            if (!errors.IsEmpty)
            {
                return;
            }

            if (draft.MedicalRequestId is not null)
            {
                // Unlinked: an exam that is typed in always says something about fitness.
                draft.MedicalRequestId = null;
                draft.DecidesStatus = true;
            }

            draft.ExamDate = values.ExamDate;
            draft.ClinicId = values.ClinicId;
            draft.ExternalProvider = provider;
            draft.Outcome = outcome;
            draft.RestrictionSummary = restrictions;
        }

        draft.PhysicianName = physician;
        draft.PhysicianLicense = license;
        draft.Notes = notes;
    }

    /// <summary>Step 3's own fields: the certificates that an update withdraws. The certificates themselves have their endpoints.</summary>
    public static IReadOnlyList<(int CertificateId, string Reason)> CheckCertificatesStep(
        RecordDraftState state, RecordDraftValues values, bool complete, FieldErrors errors)
    {
        var chosen = values.Withdrawals ?? [];
        if (chosen.Count > 0 && state.Base is null)
        {
            errors.Add(RecordDraftFields.Withdrawals, WithdrawOnlyWhenUpdating);
        }

        var valid = new List<(int, string)>();
        foreach (var withdrawal in chosen.DistinctBy(w => w.CertificateId))
        {
            if (withdrawal.CertificateId is not { } id || state.Current.All(c => c.Id != id))
            {
                errors.Add(RecordDraftFields.Withdrawals, NotInUse);
            }
            else if (state.Certificates.Any(c => c.ReplacesCertificateId == id))
            {
                errors.Add(RecordDraftFields.Withdrawals, ReplacedAndWithdrawn);
            }
            else if (withdrawal.Reason is not { } reason || !WithdrawalReasons.Choices.Contains(reason))
            {
                errors.Add(RecordDraftFields.Withdrawals, UnknownChoice);
            }
            else
            {
                valid.Add((id, reason));
            }
        }

        if (complete && state.Draft.Kind == RecordEntryKind.CertificateFiling && state.Certificates.Count == 0)
        {
            errors.Add(RecordDraftFields.Certificates, AddCertificate);
        }

        return valid;
    }

    /// <summary>
    /// The certificate form. Without an expiry date, a type that needs one gets it from the validity rule. Nothing is
    /// changed when there are errors.
    /// </summary>
    /// <param name="certificate">The draft certificate; its values are set.</param>
    /// <param name="existing">True when it is being changed: it may keep a type that isn't offered any more.</param>
    public static void ApplyCertificate(
        RecordDraftState state, CrewCertificate certificate, bool existing, RecordCertificateInput input, DateOnly today, FieldErrors errors)
    {
        var code = MedicalRequestText.Normalize(input.TypeCode);
        var type = state.Types.FirstOrDefault(t => t.Code == code && (t.IsActive || (existing && t.Id == certificate.CertificateTypeId)));
        if (type is null)
        {
            errors.Add(RecordDraftFields.TypeCode, code is null ? ChooseType : UnknownChoice);
        }

        var issuer = Text(input.Issuer, CrewCertificate.IssuerMaxLength, RecordDraftFields.Issuer, errors);
        if (issuer is null && !errors.Has(RecordDraftFields.Issuer))
        {
            errors.Add(RecordDraftFields.Issuer, IssuerRequired);
        }

        var number = Text(input.Number, CrewCertificate.NumberMaxLength, RecordDraftFields.Number, errors);
        var issuedOn = Date(input.IssuedOn, RecordDraftFields.IssuedOn, errors);
        var expiresOn = Date(input.ExpiresOn, RecordDraftFields.ExpiresOn, errors);
        if (issuedOn is null && !errors.Has(RecordDraftFields.IssuedOn))
        {
            errors.Add(RecordDraftFields.IssuedOn, IssuedOnRequired);
        }
        else if (issuedOn > today)
        {
            errors.Add(RecordDraftFields.IssuedOn, InFuture);
        }

        if (type is not null && issuedOn is { } issued && !errors.Has(RecordDraftFields.ExpiresOn))
        {
            var rule = state.ClearanceRule(state.Draft.Purpose);
            if (expiresOn is null && type.NeedsExpiry)
            {
                expiresOn = CertificateValidity.DefaultUntil(type, issued, rule);
            }

            if (expiresOn is null && type.NeedsExpiry)
            {
                errors.Add(RecordDraftFields.ExpiresOn, NotADate);
            }
            else if (expiresOn < issued)
            {
                errors.Add(RecordDraftFields.ExpiresOn, BeforeIssue);
            }

            // Later than the policy allows isn't refused here: the validation panel shows it as a failure, with the latest date.
        }

        // Only a type that has an outcome keeps one.
        var outcome = type is { NeedsOutcome: true } ? Choice<CertificateOutcome>(input.Outcome, RecordDraftFields.Outcome, errors) : null;
        if (type is { NeedsOutcome: true } && outcome is null && !errors.Has(RecordDraftFields.Outcome))
        {
            errors.Add(RecordDraftFields.Outcome, ChooseOutcome);
        }

        int? replaces = null;
        if (MedicalRequestText.Normalize(input.ReplacesCertificateId) is { } text)
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || state.Current.FirstOrDefault(c => c.Id == id) is not { } replaced)
            {
                errors.Add(RecordDraftFields.ReplacesCertificateId, NotInUse);
            }
            else if (type is not null && replaced.CertificateTypeId != type.Id)
            {
                errors.Add(RecordDraftFields.ReplacesCertificateId, OtherType);
            }
            else if (state.Certificates.Any(c => !ReferenceEquals(c, certificate) && c.ReplacesCertificateId == id))
            {
                errors.Add(RecordDraftFields.ReplacesCertificateId, AlreadyReplaced);
            }
            else if (state.Withdrawals.Any(w => w.CertificateId == id))
            {
                errors.Add(RecordDraftFields.ReplacesCertificateId, ReplacedAndWithdrawn);
            }
            else
            {
                replaces = id;
            }
        }

        if (!errors.IsEmpty)
        {
            return;
        }

        certificate.CertificateTypeId = type!.Id;
        certificate.Issuer = issuer;
        certificate.Number = number;
        certificate.IssuedOn = issuedOn!.Value;
        certificate.ExpiresOn = expiresOn;
        certificate.Outcome = outcome;
        certificate.ReplacesCertificateId = replaces;
    }

    /// <summary>The type the form names, or null when it isn't one of the client's.</summary>
    public static CrewCertificateType? TypeOf(RecordDraftState state, RecordCertificateInput input)
    {
        var code = MedicalRequestText.Normalize(input.TypeCode);
        return state.Types.FirstOrDefault(t => t.Code == code);
    }

    /// <summary>The same certificate again, e.g. a form sent twice after a lost answer.</summary>
    public static bool IsSameCertificate(CrewCertificate a, CrewCertificate b) =>
        a.CertificateTypeId == b.CertificateTypeId && a.Issuer == b.Issuer && a.Number == b.Number && a.IssuedOn == b.IssuedOn
        && a.ExpiresOn == b.ExpiresOn && a.Outcome == b.Outcome && a.ReplacesCertificateId == b.ReplacesCertificateId;

    /// <summary>What kind of document a certificate's file is.</summary>
    public static string DocumentTypeCodeOf(string certificateTypeCode) => certificateTypeCode switch
    {
        StandardCrewRecords.MedicalCertificateCode => StandardDocumentTypes.ClearanceCertificateCode,
        StandardCrewRecords.FitToWorkClearanceCode => StandardDocumentTypes.FitToWorkAssessmentCode,
        StandardCrewRecords.VaccinationCode => StandardDocumentTypes.VaccinationRecordCode,
        StandardCrewRecords.DrugAlcoholTestCode => StandardDocumentTypes.DrugTestResultCode,
        _ => StandardDocumentTypes.OtherCode,
    };

    // ---- The whole draft ----

    /// <summary>The rules of decision 7 over the draft, and that no step was left unfinished.</summary>
    public static RecordValidationResult Validate(RecordDraftState state, DateOnly today)
    {
        var draft = state.Draft;
        var withdrawn = state.Withdrawals.Select(w => w.CertificateId).ToHashSet();
        var kept = state.Current.Where(c => !withdrawn.Contains(c.Id)).ToList();
        var typeCodes = state.DocumentTypes.ToDictionary(t => t.Id, t => t.Code);

        // A certificate's file counts through its certificate, not through its document type.
        var ofCertificates = state.Certificates.Select(c => c.CrewRecordAttachmentId).OfType<int>().ToHashSet();
        RecordFileFacts Facts(CrewRecordAttachment file, bool supporting) => new(
            file.ContentType, file.SizeBytes, file.Sha256, supporting ? typeCodes.GetValueOrDefault(file.DocumentTypeId) : null, supporting ? file.Coverage : null);

        var result = RecordValidator.Validate(new RecordValidationInput(
            today,
            draft,
            state.Certificates,
            [.. state.Files.Select(f => Facts(f, !ofCertificates.Contains(f.Id)))],
            new RecordCrewFacts(InCompany: true, state.Crew.IsActive, draft.StartVesselId, state.Crew.Vessel?.Id),
            kept,
            state.Certificates.Select(c => c.ReplacesCertificateId).OfType<int>().ToHashSet(),
            state.Entries,
            state.Types,
            state.ClearanceRule(draft.Purpose),
            state.Requirements)
        {
            CarriedFiles = [.. state.EarlierFiles.Select(f => Facts(f, supporting: true))],
            CarriedCertificates = [.. kept.Where(c => state.EarlierVersions.Contains(c.EntryId))],
        });

        var unfinished = UnfinishedSteps(draft)
            .Select(step => new RecordCheck(
                RecordRules.Completeness, CheckLevel.Fail, "step-unfinished", new Dictionary<string, string> { ["step"] = step }))
            .ToList();
        return unfinished.Count == 0
            ? result
            : result with
            {
                Checks = [.. result.Checks.Where(c => c is not { Rule: RecordRules.Completeness, Level: CheckLevel.Pass }), .. unfinished],
            };
    }

    /// <summary>The steps that Save as Draft left without a required field.</summary>
    public static IReadOnlyList<string> UnfinishedSteps(MedicalRecordEntry draft)
    {
        if (draft.Kind == RecordEntryKind.CertificateFiling)
        {
            return [];
        }

        var steps = new List<string>();
        if (draft.Purpose is null || draft.Coverage.Count == 0
            || (draft.Purpose == RecordPurpose.Other && draft.PurposeOtherText is null)
            || (draft.Coverage.Contains(RecordCoverage.Other) && draft.CoverageOtherText is null))
        {
            steps.Add(RecordDraftSteps.Crew);
        }

        if (draft.ExamDate is null || draft.Outcome is not { } outcome
            || (draft.ClinicId is null && draft.ExternalProvider is null && draft.MedicalRequestId is null)
            || (RecordOutcomes.NeedsRestrictions(outcome) && draft.RestrictionSummary is null)
            || (draft.PhysicianLicense is not null && draft.PhysicianName is null))
        {
            steps.Add(RecordDraftSteps.Details);
        }

        return steps;
    }

    /// <summary>Another active record of the draft's medical request; null when there is none.</summary>
    public static ExistingRecord? RecordOfRequest(RecordDraftState state, int? requestId) =>
        requestId is not null
        && state.Entries.FirstOrDefault(e => e.Status == RecordEntryStatus.Active && e.MedicalRequestId == requestId && !ReferenceEquals(e, state.Base)) is { } entry
            ? new ExistingRecord(entry.Id, entry.RecordNumber!)
            : null;

    /// <summary>
    /// Makes the draft the crew member's record: withdraws and replaces certificates and ends a clearance that an Unfit
    /// outcome ends. An update has superseded its base before.
    /// </summary>
    public static void Create(RecordDraftState state, string recordNumber, int by, DateTimeOffset at, Guid idempotencyKey, string? reviewNotes)
    {
        state.Draft.Activate(recordNumber, by, at, idempotencyKey, reviewNotes);
        foreach (var withdrawal in state.Withdrawals)
        {
            // One that a record created meanwhile already took out of use needs nothing more.
            state.Current.FirstOrDefault(c => c.Id == withdrawal.CertificateId && c.State == CertificateState.Current)?.Withdraw(withdrawal.Reason, by, at);
        }

        RecordFiling.File(state.Draft, state.Certificates, state.Current, state.Entries, state.Types);
    }

    /// <summary>
    /// What the crew member's profile will say, by creating the record on the loaded rows. Only for a draft that can be
    /// created, and only when nothing is saved afterwards.
    /// </summary>
    public static CrewRecordFacts FactsAfterCreating(RecordDraftState state, int by, DateTimeOffset at)
    {
        if (state.Base is { } earlier)
        {
            state.Draft.Supersede(earlier);
        }

        Create(state, RecordNumber.Format(at.Year, 1), by, at, Guid.NewGuid(), reviewNotes: null);
        return CrewCompliance.Facts(
            CrewCompliance.CurrentExam([.. state.Entries, state.Draft]),
            [.. state.Current, .. state.Certificates],
            state.Requirements,
            state.Types.FirstOrDefault(t => t.Code == StandardCrewRecords.FitToWorkClearanceCode)?.Id);
    }

    // ---- Views ----

    public static RecordDraftView ViewOf(RecordDraftState state, DateOnly today)
    {
        var draft = state.Draft;
        var types = state.Types.ToDictionary(t => t.Id);
        var documentTypes = state.DocumentTypes.ToDictionary(t => t.Id);
        var files = state.Files.ToDictionary(f => f.Id);
        var ofCertificates = state.Certificates.Select(c => c.CrewRecordAttachmentId).OfType<int>().ToHashSet();
        string Status(CrewCertificate c) => c.Outcome == CertificateOutcome.NotAcceptable ? "problem" : CrewRecordCodes.Of(CrewCompliance.StatusOf(c.ExpiresOn, today));
        var clearanceRule = state.ClearanceRule(draft.Purpose);
        string DraftStatus(CrewCertificate c) =>
            RecordValidator.HasDateProblem(c, types[c.CertificateTypeId], clearanceRule, today) ? "problem" : Status(c);
        return new RecordDraftView(
            draft.Id,
            draft.Version,
            RecordDraftModes.Of(draft),
            new DraftCrewView(state.Crew.Id, state.Crew.EmployeeNumber, $"{state.Crew.FamilyName}, {state.Crew.GivenName}", state.Crew.Rank, state.Crew.Vessel),
            state.Base is { } earlier ? new DraftBaseView(earlier.Id, earlier.RecordNumber!, earlier.Status == RecordEntryStatus.Active) : null,
            draft.Purpose,
            draft.PurposeOtherText,
            [.. draft.Coverage.Select(c => c.ToString())],
            draft.CoverageOtherText,
            draft.ExamDate,
            draft.ClinicId,
            state.ClinicName,
            draft.ExternalProvider,
            draft.PhysicianName,
            draft.PhysicianLicense,
            draft.Outcome,
            draft.RestrictionSummary,
            draft.Notes,
            draft.MedicalRequestId is { } request ? new DraftRequestView(request, state.RequestNumber ?? "", state.Base?.MedicalRequestId is not null) : null,
            [
                .. state.Certificates.Select(c => new DraftCertificateView(
                    c.Id, c.Version, types[c.CertificateTypeId].Code, types[c.CertificateTypeId].Name, c.Issuer, c.Number, c.IssuedOn, c.ExpiresOn, c.Outcome,
                    DraftStatus(c), c.ReplacesCertificateId,
                    c.CrewRecordAttachmentId is { } fileId ? FileOf(files[fileId]) : null)),
            ],
            [
                .. state.Current.OrderBy(c => types[c.CertificateTypeId].SortOrder).ThenByDescending(c => c.IssuedOn).ThenByDescending(c => c.Id)
                    .Select(c => new HeldCertificateView(
                        c.Id, types[c.CertificateTypeId].Code, types[c.CertificateTypeId].Name, c.Issuer, c.Number, c.IssuedOn, c.ExpiresOn, c.Outcome,
                        Status(c), c.CrewRecordAttachmentId is not null || c.MedicalRequestAttachmentId is not null,
                        state.Withdrawals.FirstOrDefault(w => w.CertificateId == c.Id)?.Reason)),
            ],
            [
                .. state.Files.Where(f => !ofCertificates.Contains(f.Id)).Select(f => new DraftAttachmentView(
                    f.Id, f.DocumentTypeId, documentTypes[f.DocumentTypeId].Name, documentTypes[f.DocumentTypeId].Sensitivity, f.Coverage,
                    f.OriginalFileName, f.ContentType, f.SizeBytes, f.CreatedAt)),
            ],
            draft.NoIncidentsDeclared,
            state.OpenUpdate is { } update ? new DraftUpdateRequestView(update.Id, update.ReasonCode, update.DueDate) : null,
            draft.ModifiedAt ?? draft.CreatedAt);
    }

    /// <param name="after">Null when the record can't be created.</param>
    public static RecordValidationView ViewOf(RecordValidationResult result, CrewRecordFacts? after, DateOnly today) => new(
        Code(result.Level),
        [.. result.Checks.Select(c => new RecordCheckView(c.Rule, Code(c.Level), $"{c.Rule}.{c.Message}", c.Params))],
        result.Completeness,
        after is null ? null : CrewRecordCodes.Of(CrewCompliance.ComplianceOf(after, today)),
        after is null ? null : CrewRecordCodes.Of(CrewCompliance.ReadinessOf(after, today)));

    private static string Code(CheckLevel level) => level switch
    {
        CheckLevel.Pass => "pass",
        CheckLevel.Warn => "warn",
        _ => "fail",
    };

    private static DraftFileView FileOf(CrewRecordAttachment file) => new(file.Id, file.OriginalFileName, file.ContentType, file.SizeBytes);

    // ---- Fields ----

    /// <summary>One of the enum's names, whatever the case; never its number.</summary>
    public static T? Choice<T>(string? text, string field, FieldErrors errors)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (var value in Enum.GetValues<T>())
        {
            if (string.Equals(value.ToString(), text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        if (!errors.Has(field))
        {
            errors.Add(field, UnknownChoice);
        }

        return null;
    }

    public static string? Text(string? text, int maxLength, string field, FieldErrors errors)
    {
        var value = MedicalRequestText.Normalize(text);
        if (value?.Length > maxLength)
        {
            errors.Add(field, TooLong(maxLength));
            return null;
        }

        return value;
    }

    /// <summary>The text of "Others (specify)"; dropped when Others isn't chosen.</summary>
    private static string? OtherText(bool chosen, string? text, string field, bool complete, FieldErrors errors)
    {
        if (!chosen)
        {
            return null;
        }

        var value = Text(text, MedicalRecordEntry.OtherTextMaxLength, field, errors);
        if (value is null && complete && !errors.Has(field))
        {
            errors.Add(field, Specify);
        }

        return value;
    }

    private static DateOnly? Date(string? text, string field, FieldErrors errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors.Add(field, NotADate);
        return null;
    }
}
