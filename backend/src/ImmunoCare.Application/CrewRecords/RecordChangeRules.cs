using System.Globalization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>
/// The rules of a record update (crew-medical-records.md, E2): the fields before and after, the documents it needs, when it
/// needs an approval, and its own checks beside the wizard's. Pure: the service loads, calls these and saves.
/// </summary>
public static class RecordChangeRules
{
    /// <summary>The rule codes of <see cref="Checks"/>, beside <see cref="RecordRules"/>.</summary>
    public const string ChangeRule = "change";
    public const string DocumentsRule = "documents";
    public const string DeploymentRule = "deployment";

    public const string CertificateKind = "certificate";
    public const string ExamKind = "examination";

    /// <summary>The certificate's own file.</summary>
    public const string CertificateFile = "certificate-file";

    /// <summary>What a changed fitness outcome is based on.</summary>
    public const string FitnessDocument = "fitness-document";

    /// <summary>The document field's values: names are clinical and change nothing about the record.</summary>
    public const string OnFile = "on-file";
    public const string NewFile = "new-file";

    /// <summary>
    /// The short rule list of E2: any one of these for a changed outcome. The requirements matrix lists certificate types, not
    /// documents per change. TODO(medical-review).
    /// </summary>
    public static readonly IReadOnlyList<string> FitnessDocumentTypes =
        [StandardDocumentTypes.FitToWorkAssessmentCode, StandardDocumentTypes.MedicalExamReportCode];

    /// <summary>The update types offered for a record: a new examination is a new record, and one is never taken out of use.</summary>
    public static IReadOnlyList<RecordChangeType> TypesFor(bool exam) =>
        exam ? [RecordChangeType.Correct] : [RecordChangeType.Update, RecordChangeType.Correct, RecordChangeType.EndUse];

    // ---- Before and after ----

    /// <summary>Every field of the record, as it is and as the update makes it.</summary>
    public static IReadOnlyList<RecordFieldChange> Fields(RecordChangeState state) => state.OfExam ? ExamFields(state) : CertificateFields(state);

    private static List<RecordFieldChange> CertificateFields(RecordChangeState state)
    {
        var (current, updated) = (state.Subject, state.NewCertificate);
        var ended = state.Update.Type == RecordChangeType.EndUse;
        var after = ended ? current : updated;
        string? TypeOf(CrewCertificate? c) => c is null ? null : state.Record.Types.First(t => t.Id == c.CertificateTypeId).Code;
        var fields = new List<RecordFieldChange>
        {
            new(RecordChangeFields.CertificateType, TypeOf(current), TypeOf(after)),
            new(RecordChangeFields.Issuer, current?.Issuer, after?.Issuer),
            new(RecordChangeFields.Number, current?.Number, after?.Number),
            new(RecordChangeFields.IssuedOn, Iso(current?.IssuedOn), Iso(after?.IssuedOn)),
            new(RecordChangeFields.ExpiresOn, Iso(current?.ExpiresOn), Iso(after?.ExpiresOn)),
        };
        if (current?.Outcome is not null || after?.Outcome is not null)
        {
            fields.Add(new RecordFieldChange(RecordChangeFields.CertificateOutcome, current?.Outcome?.ToString(), after?.Outcome?.ToString()));
        }

        var onFile = current is { CrewRecordAttachmentId: null, MedicalRequestAttachmentId: null } or null ? null : OnFile;
        fields.Add(new RecordFieldChange(RecordChangeFields.Document, onFile, updated?.CrewRecordAttachmentId is not null ? NewFile : onFile));
        if (ended)
        {
            fields.Add(new RecordFieldChange(RecordChangeFields.WithdrawReason, null, state.Record.Withdrawals.FirstOrDefault()?.Reason));
        }

        fields.Add(new RecordFieldChange(RecordChangeFields.Remarks, RemarksOf(current), state.Record.Draft.Notes));
        return fields;
    }

    /// <summary>A certificate's own remarks; one filed with an examination has none of its own.</summary>
    public static string? RemarksOf(CrewCertificate? certificate) =>
        certificate?.Entry is { Kind: RecordEntryKind.CertificateFiling } entry ? entry.Notes : null;

    private static List<RecordFieldChange> ExamFields(RecordChangeState state)
    {
        var (current, updated) = (state.Record.Base, state.Record.Draft);
        return
        [
            new(RecordChangeFields.ExamDate, Iso(current?.ExamDate), Iso(updated.ExamDate)),
            new(RecordChangeFields.Provider, current?.ClinicId is null ? current?.ExternalProvider : state.BaseClinicName, updated.ClinicId is null ? updated.ExternalProvider : state.Record.ClinicName),
            new(RecordChangeFields.PhysicianName, current?.PhysicianName, updated.PhysicianName),
            new(RecordChangeFields.PhysicianLicense, current?.PhysicianLicense, updated.PhysicianLicense),
            new(RecordChangeFields.FitnessOutcome, current?.Outcome?.ToString(), updated.Outcome?.ToString()),
            new(RecordChangeFields.RestrictionSummary, current?.RestrictionSummary, updated.RestrictionSummary),
            new(RecordChangeFields.Remarks, current?.Notes, updated.Notes),
        ];
    }

    /// <summary>Whether the update's form can change the field.</summary>
    public static bool IsEditable(RecordChangeState state, string field)
    {
        if (state.OfExam)
        {
            // A medical request's own facts are corrected on the request.
            return state.Record.Draft.MedicalRequestId is null
                || field is RecordChangeFields.PhysicianName or RecordChangeFields.PhysicianLicense or RecordChangeFields.Remarks;
        }

        return state.Update.Type switch
        {
            RecordChangeType.EndUse => field is RecordChangeFields.WithdrawReason or RecordChangeFields.Remarks,
            RecordChangeType.Add => true,
            // A certificate only takes the place of one of its own type.
            _ => field != RecordChangeFields.CertificateType,
        };
    }

    // ---- Documents ----

    /// <summary>What this update needs before it can be submitted; anything else is optional.</summary>
    public static IReadOnlyList<RecordChangeRequirementView> Requirements(RecordChangeState state)
    {
        if (!state.OfExam)
        {
            return state.Update.Type == RecordChangeType.EndUse
                ? []
                : [new RecordChangeRequirementView(CertificateFile, [], state.NewCertificate?.CrewRecordAttachmentId is not null)];
        }

        if (state.Record.Draft.Outcome == state.Record.Base?.Outcome)
        {
            return [];
        }

        var types = state.Record.DocumentTypes.Where(t => FitnessDocumentTypes.Contains(t.Code)).Select(t => t.Id).ToHashSet();
        return [new RecordChangeRequirementView(FitnessDocument, FitnessDocumentTypes, state.Record.Files.Exists(f => types.Contains(f.DocumentTypeId)))];
    }

    // ---- Checks ----

    /// <summary>The wizard's checks over the new values, and this update's own.</summary>
    public static RecordValidationResult Validate(RecordChangeState state, DateOnly today)
    {
        var result = RecordDraftRules.Validate(state.Record, today);
        return result with { Checks = [.. result.Checks.Where(c => !IsAboutTheCrewStep(c)), .. Checks(state)] };
    }

    /// <summary>
    /// The wizard's first step asks what the record covers. A record update can't set it, and a record made from a finalized
    /// medical request covers nothing, so it could never be corrected.
    /// </summary>
    private static bool IsAboutTheCrewStep(RecordCheck check) =>
        check is { Rule: RecordRules.Completeness, Message: "step-unfinished" } && check.Params.GetValueOrDefault("step") == RecordDraftSteps.Crew;

    private static List<RecordCheck> Checks(RecordChangeState state)
    {
        var checks = new List<RecordCheck>();
        void Add(string rule, CheckLevel level, string message, params (string Key, string Value)[] parameters) =>
            checks.Add(new RecordCheck(rule, level, message, parameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)));

        if (state.Update.NeededBy is null)
        {
            Add(ChangeRule, CheckLevel.Fail, "request-unfinished");
        }

        if (state.Update.Type == RecordChangeType.EndUse && state.Record.Withdrawals.Count == 0)
        {
            Add(ChangeRule, CheckLevel.Fail, "reason-missing");
        }
        else if (!Fields(state).Any(f => f.Changed))
        {
            Add(ChangeRule, CheckLevel.Fail, "none");
        }

        if (state is { Update.Type: RecordChangeType.Update, Subject: { } current, NewCertificate: { } updated } && updated.IssuedOn <= current.IssuedOn)
        {
            // An older or equally old one corrects the record: it isn't newer.
            Add(ChangeRule, CheckLevel.Fail, "not-newer", ("issued", Iso(current.IssuedOn)!));
        }

        foreach (var missing in Requirements(state).Where(r => !r.Uploaded))
        {
            Add(DocumentsRule, CheckLevel.Fail, missing.Code);
        }

        if (state.Deployment is { } deployment && state.NewCertificate?.ExpiresOn < deployment.JoiningDate)
        {
            Add(DeploymentRule, CheckLevel.Warn, "expires-before-joining", ("joining", Iso(deployment.JoiningDate)!));
        }

        foreach (var rule in new[] { ChangeRule, DocumentsRule }.Where(rule => checks.TrueForAll(c => c.Rule != rule)))
        {
            Add(rule, CheckLevel.Pass, RecordCheck.Ok);
        }

        return checks;
    }

    /// <summary>
    /// Whether it needs an approval even from somebody with <c>apply-update</c>: the fitness outcome, the restrictions or the
    /// exam date change.
    /// </summary>
    public static bool ChangesFitness(RecordChangeState state) =>
        state is { OfExam: true, Record: { Base: { } current, Draft: { } updated } }
        && (current.Outcome != updated.Outcome || current.ExamDate != updated.ExamDate
            || !string.Equals(current.RestrictionSummary, updated.RestrictionSummary, StringComparison.Ordinal));

    /// <summary><c>yyyy-MM-dd</c>.</summary>
    public static string? Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>One line on why a crew member is or isn't ready: codes for the browser's text. Status level.</summary>
public static class ReadinessReasons
{
    public const string Ready = "ready";
    public const string Restrictions = "restrictions";
    public const string NoRecord = "no-record";
    public const string Unfit = "unfit";
    public const string ResultPending = "result-pending";
    public const string CertificateExpired = "certificate-expired";
    public const string CertificateMissing = "certificate-missing";

    /// <summary>The first rule of <see cref="CrewCompliance.ReadinessOf"/> that decided it.</summary>
    public static string Of(CrewRecordFacts facts, DateOnly today) => facts switch
    {
        { MedicalStatus: CrewMedicalStatus.NoRecord } => NoRecord,
        { MedicalStatus: CrewMedicalStatus.Unfit } => Unfit,
        { MedicalStatus: CrewMedicalStatus.PendingUpdate } => ResultPending,
        _ when facts.CriticalExpiry < today => CertificateExpired,
        { CriticalMissing: true } => CertificateMissing,
        { MedicalStatus: CrewMedicalStatus.FitWithRestrictions } => Restrictions,
        _ => Ready,
    };
}
