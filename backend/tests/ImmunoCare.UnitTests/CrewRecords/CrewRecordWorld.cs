using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>Shared builders: one client's certificate types, and entries and certificates of one crew member.</summary>
internal static class CrewRecordWorld
{
    public const int Client = 1;
    public const int Crew = 8;
    public const int Clinic = 3;
    public const int Medical = 1;
    public const int FitToWork = 2;
    public const int Vaccination = 3;
    public const int DrugTest = 4;
    public const int SpecialExam = 5;
    public const int Other = 6;

    public static readonly DateOnly Today = new(2026, 12, 29);

    /// <summary>The standard types, with ids in their order.</summary>
    public static readonly IReadOnlyList<CrewCertificateType> Types = [.. StandardCrewRecords.CertificateTypes.Select((t, i) => new CrewCertificateType
    {
        Id = i + 1,
        ClientId = Client,
        Code = t.Code,
        Name = t.Name,
        SortOrder = t.SortOrder,
        NeedsExpiry = t.NeedsExpiry,
        NeedsOutcome = t.NeedsOutcome,
        UsesClearanceValidity = t.UsesClearanceValidity,
        AllowsSeveral = t.AllowsSeveral,
    })];

    /// <summary>The standard matrix.</summary>
    public static readonly IReadOnlyList<CertificateRequirement> Matrix = [.. StandardCrewRecords.Requirements.Select((r, i) => new CertificateRequirement
    {
        Id = i + 1,
        ClientId = Client,
        CertificateTypeId = Types.Single(t => t.Code == r.TypeCode).Id,
        IsCritical = r.IsCritical,
        Condition = r.Condition,
    })];

    private static int nextId = 100;

    public static MedicalRecordEntry Draft(
        FitnessOutcome? outcome = FitnessOutcome.FitToWork, DateOnly? exam = null, int? clinic = Clinic,
        RecordEntryKind kind = RecordEntryKind.MedicalRecord) => new()
        {
            Id = Interlocked.Increment(ref nextId),
            ClientId = Client,
            CrewMemberId = Crew,
            Kind = kind,
            Purpose = RecordPurpose.Peme,
            ExamDate = kind == RecordEntryKind.MedicalRecord ? exam ?? Today : null,
            ClinicId = clinic,
            Outcome = outcome,
            RestrictionSummary = outcome == FitnessOutcome.FitWithRestrictions ? "No work at heights." : null,
        };

    public static MedicalRecordEntry Active(
        FitnessOutcome? outcome = FitnessOutcome.FitToWork, DateOnly? exam = null, int? clinic = Clinic,
        RecordEntryKind kind = RecordEntryKind.MedicalRecord)
    {
        var entry = Draft(outcome, exam, clinic, kind);
        entry.Activate(RecordNumber.Format(2026, entry.Id), 7, At(exam ?? Today), Guid.NewGuid());
        return entry;
    }

    public static CrewCertificate DraftCertificate(
        int type, DateOnly? issued = null, DateOnly? expires = null, string? number = null, CertificateOutcome? outcome = null, MedicalRecordEntry? entry = null) => new()
        {
            Id = Interlocked.Increment(ref nextId),
            ClientId = Client,
            CrewMemberId = Crew,
            EntryId = entry?.Id ?? 0,
            Entry = entry!,
            CertificateTypeId = type,
            IssuedOn = issued ?? Today,
            ExpiresOn = expires,
            Number = number,
            Outcome = outcome,
        };

    public static CrewCertificate Certificate(
        int type, DateOnly? issued = null, DateOnly? expires = null, string? number = null, CertificateOutcome? outcome = null, MedicalRecordEntry? entry = null)
    {
        var certificate = DraftCertificate(type, issued, expires, number, outcome, entry);
        certificate.File();
        return certificate;
    }

    public static DateTimeOffset At(DateOnly date, int hour = 2) => new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);

    public static FinalizedRequestFacts Request(
        string purpose = "PEME", MedicalClearance clearance = MedicalClearance.Cleared, DateOnly? exam = null, int? certificate = 51, int? assessment = 52) => new(
            Client, Crew, 1924, purpose, "Purpose name", clearance,
            clearance == MedicalClearance.ConditionallyCleared ? "No work at heights." : null,
            exam ?? Today.AddDays(-2), Today.AddDays(-1),
            clearance is MedicalClearance.Cleared or MedicalClearance.ConditionallyCleared ? Today.AddYears(1) : null,
            Clinic, "MariHealth Clinic", certificate, assessment, 9, At(Today, 5), Guid.NewGuid());
}
