using System.Security.Cryptography;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>
/// Medical summaries (crew-medical-records.md, E4, E5 and E8). Two contents are made from the same facts: one for
/// status-level readers and, when the user has clinical access, one for clinical readers. Each gets its own PDF. Nothing
/// is filtered on the way out: a reader is given one content or the other.
/// </summary>
public sealed class MedicalSummaryService(
    IMedicalSummaryStore store,
    ICrewRecordStore records,
    ISummaryPdfWriter writer,
    IFileStorage storage,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IMedicalSummaries
{
    public const string ChooseUsers = "Choose between 1 and 20 users.";
    public const string NotAReader = "Choose active users who can view crew medical records.";
    public const string NameRequired = "Give the template a name.";
    public const string NameTaken = "You already have a template with this name.";
    public const string ChooseFormat = "Choose an output format.";

    private static readonly CrewRecordAccess StatusLevel = new(Clinical: false);

    // ---- Preview and generate ----

    public async Task<MedicalSummaryResult> PreviewAsync(int crewId, SummaryInput input, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsGenerateSummary) is { } missing)
        {
            return missing;
        }

        if (await records.FindAsync(crewId, cancellationToken) is not { } row)
        {
            return MedicalSummaryResult.NotFound;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var today = calendar.DateOf(clock.GetUtcNow());
        var access = CrewRecordAccess.Of(permissions);
        var errors = new FieldErrors();
        if (SummaryRules.Parse(input, access, today, partial: true, errors) is not { } request)
        {
            return Invalid(errors, crewId);
        }

        var sources = await store.SourcesAsync(crewId, cancellationToken);
        var facts = await FactsAsync(row, sources, calendar, access, cancellationToken);
        return new MedicalSummaryResult(RecordDraftOutcome.Done, crewId, Clinical: access.Clinical, Preview: new SummaryPreviewView(
            CrewRecordRowView.Of(row, today),
            access.Clinical,
            SummaryRules.ValidCertificates(facts.Certificates, today),
            facts.Examinations is { Count: > 0 } exams ? exams[0].ExamDate : null,
            SummaryRules.Build(request, facts, access, today, generated: false),
            [
                .. Enum.GetValues<SummaryType>().Select(t => new SummaryTypeOption(
                    SummaryCodes.Of(t), SummaryCodes.Of(SummaryRules.Defaults(t, access)), SummaryCodes.Of(SummaryRules.Required(t)), SummaryRules.IsAvailable(t, access))),
            ],
            [.. Enum.GetValues<SummarySection>().Select(s => new SummarySectionOption(SummaryCodes.Of(s), SummaryRules.IsLocked(s, access)))]));
    }

    public async Task<MedicalSummaryResult> GenerateAsync(int crewId, SummaryInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsGenerateSummary) is { } missing)
        {
            return missing;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var today = calendar.DateOf(now);
        var access = CrewRecordAccess.Of(permissions);
        var userId = currentUser.UserId!.Value;
        await using var session = await store.BeginAsync(cancellationToken);
        if (!await session.LockCrewAsync(crewId, cancellationToken) || await records.FindAsync(crewId, cancellationToken) is not { } row)
        {
            return MedicalSummaryResult.NotFound;
        }

        var errors = new FieldErrors();
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            errors.Add(SummaryFields.IdempotencyKey, RecordUpdateService.KeyRequired);
        }

        var notes = RecordDraftRules.Text(input.Notes, MedicalSummary.NotesMaxLength, SummaryFields.Notes, errors);
        if (SummaryRules.Parse(input, access, today, partial: false, errors) is not { } request)
        {
            return Invalid(errors, crewId);
        }

        if (await session.ByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.CrewMemberId == crewId && earlier.GeneratedBy == userId && earlier.Type == request.Type && earlier.PeriodFrom == request.From
                && earlier.PeriodTo == request.To && earlier.Notes == notes && earlier.Sections.SequenceEqual(request.Sections)
                ? new MedicalSummaryResult(
                    RecordDraftOutcome.Replayed, crewId, Clinical: earlier.ClinicalSnapshot is not null, Generated: new SummaryGeneratedView(earlier.Id, earlier.Number))
                : new MedicalSummaryResult(RecordDraftOutcome.Conflict, crewId, SummaryConflicts.KeyReused);
        }

        var sources = await store.SourcesAsync(crewId, cancellationToken);
        var facts = await FactsAsync(row, sources, calendar, access, cancellationToken);
        var status = SummaryRules.Build(request, facts, StatusLevel, today, generated: true);
        var clinical = access.Clinical ? SummaryRules.Build(request, facts, access, today, generated: true) : null;
        var summary = new MedicalSummary
        {
            ClientId = session.ClientId,
            CrewMemberId = crewId,
            Number = await session.NextNumberAsync(today.Year, cancellationToken),
            VerificationCode = VerificationCode.New(),
            Type = request.Type,
            PeriodFrom = request.From,
            PeriodTo = request.To,
            Sections = [.. request.Sections],
            Notes = notes,
            StatusSnapshot = status.ToJson(),
            ClinicalSnapshot = clinical?.ToJson(),
            EntryIds = [.. sources.ActiveEntryIds],
            CertificateIds = [.. sources.CertificateIds],
            GeneratedBy = userId,
            GeneratedAt = now,
            IdempotencyKey = key,
        };

        var company = await session.CompanyNameAsync(cancellationToken);
        var author = await store.UserNameAsync(userId, cancellationToken) ?? "";
        byte[] Pdf(SummaryContent content, SummaryLevel level) => writer.Write(new SummaryDocument(
            company, summary.Number, summary.VerificationCode, TimeZoneInfo.ConvertTime(now, calendar.Zone), author,
            level == SummaryLevel.Clinical || clinical is null ? notes : null, level == SummaryLevel.Clinical, content));

        List<(SummaryLevel Level, byte[] Content)> files = [(SummaryLevel.Status, Pdf(status, SummaryLevel.Status))];
        if (clinical is not null)
        {
            files.Add((SummaryLevel.Clinical, Pdf(clinical, SummaryLevel.Clinical)));
        }

        var documents = new List<CrewGeneratedDocument>();
        var saved = false;
        try
        {
            foreach (var (level, content) in files)
            {
                var document = new CrewGeneratedDocument
                {
                    ClientId = session.ClientId,
                    Level = level,
                    StorageKey = StorageKeys.New(session.ClientId, now),
                    Sha256 = HashOf(content),
                    SizeBytes = content.LongLength,
                };
                documents.Add(document);
                using var stream = new MemoryStream(content, writable: false);
                await storage.SaveAsync(document.StorageKey, stream, cancellationToken);
            }

            await session.AddAsync(summary, documents, cancellationToken);
            await session.CommitAsync(cancellationToken);
            saved = true;
        }
        finally
        {
            if (!saved)
            {
                foreach (var document in documents)
                {
                    await storage.TryDeleteAsync(document.StorageKey, CancellationToken.None);
                }
            }
        }

        return new MedicalSummaryResult(
            RecordDraftOutcome.Done, crewId, Clinical: clinical is not null, Generated: new SummaryGeneratedView(summary.Id, summary.Number));
    }

    // ---- Read ----

    public async Task<MedicalSummaryResult> GetAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        if (await store.FindAsync(id, cancellationToken) is not { } summary)
        {
            return MedicalSummaryResult.NotFound;
        }

        var clinical = ReadsClinical(summary);
        var userId = currentUser.UserId!.Value;
        var canShare = permissions.Has(Permissions.CrewRecordsShareSummary);
        return new MedicalSummaryResult(RecordDraftOutcome.Done, summary.CrewMemberId, Clinical: clinical, View: new MedicalSummaryView(
            summary.Id,
            summary.Number,
            VerificationCode.Display(summary.VerificationCode),
            summary.GeneratedAt,
            await store.UserNameAsync(summary.GeneratedBy, cancellationToken),
            clinical,
            clinical || summary.ClinicalSnapshot is null ? summary.Notes : null,
            SummaryContent.FromJson(clinical ? summary.ClinicalSnapshot! : summary.StatusSnapshot),
            await CanDownloadAsync(id, userId, cancellationToken),
            canShare,
            canShare || summary.GeneratedBy == userId ? await store.SharesAsync(id, cancellationToken) : null));
    }

    public async Task<MedicalSummaryResult> FileAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing() is { } missing)
        {
            return missing;
        }

        if (await store.FindAsync(id, cancellationToken) is not { } summary)
        {
            return MedicalSummaryResult.NotFound;
        }

        if (!await CanDownloadAsync(id, currentUser.UserId!.Value, cancellationToken))
        {
            return new MedicalSummaryResult(RecordDraftOutcome.Refused, summary.CrewMemberId, MissingPermission: Permissions.CrewRecordsGenerateSummary);
        }

        var clinical = ReadsClinical(summary);
        var document = await store.DocumentAsync(id, clinical ? SummaryLevel.Clinical : SummaryLevel.Status, cancellationToken);
        var content = document is null ? null : await ReadAsync(document, cancellationToken);
        return content is null
            ? new MedicalSummaryResult(RecordDraftOutcome.Conflict, summary.CrewMemberId, SummaryConflicts.FileUnavailable)
            : new MedicalSummaryResult(
                RecordDraftOutcome.Done, summary.CrewMemberId, Clinical: clinical, File: new SummaryFile($"{summary.Number}.pdf", content, clinical));
    }

    /// <summary>The file as it was made: one that was changed or lost in storage isn't served.</summary>
    private async Task<byte[]?> ReadAsync(CrewGeneratedDocument document, CancellationToken cancellationToken)
    {
        await using var stored = await storage.OpenReadAsync(document.StorageKey, cancellationToken);
        if (stored is null)
        {
            return null;
        }

        using var copy = new MemoryStream();
        await stored.CopyToAsync(copy, cancellationToken);
        var content = copy.ToArray();
        return HashOf(content) == document.Sha256 ? content : null;
    }

    // ---- Share ----

    public async Task<MedicalSummaryResult> ShareOptionsAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsShareSummary) is { } missing)
        {
            return missing;
        }

        return await store.FindAsync(id, cancellationToken) is not { } summary
            ? MedicalSummaryResult.NotFound
            : new MedicalSummaryResult(RecordDraftOutcome.Done, summary.CrewMemberId, ShareOptions: new SummaryShareOptionsView(
                await RecipientsAsync(summary, cancellationToken)));
    }

    public async Task<MedicalSummaryResult> ShareAsync(int id, SummaryShareInput input, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsShareSummary) is { } missing)
        {
            return missing;
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await store.FindAsync(id, cancellationToken) is not { } summary)
        {
            return MedicalSummaryResult.NotFound;
        }

        var errors = new FieldErrors();
        var userIds = input.UserIds?.Distinct().Order().ToList() ?? [];
        if (userIds.Count is 0 or > MedicalSummaryShare.MaxPerCommand)
        {
            errors.Add(SummaryFields.UserIds, ChooseUsers);
        }
        else if (userIds.Except((await RecipientsAsync(summary, cancellationToken)).Select(u => u.Id)).Any())
        {
            errors.Add(SummaryFields.UserIds, NotAReader);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors, summary.CrewMemberId);
        }

        var shared = await session.ShareAsync(id, userIds, currentUser.UserId!.Value, clock.GetUtcNow(), cancellationToken);
        await session.CommitAsync(cancellationToken);
        return new MedicalSummaryResult(RecordDraftOutcome.Done, summary.CrewMemberId, Shared: new SummarySharedView(shared));
    }

    /// <summary>With what each will see: a status-level summary has no clinical content for anyone.</summary>
    private async Task<IReadOnlyList<SummaryRecipientView>> RecipientsAsync(MedicalSummary summary, CancellationToken cancellationToken) =>
    [
        .. (await store.RecipientsAsync(summary.Id, currentUser.UserId!.Value, cancellationToken))
            .Select(u => u with { Clinical = u.Clinical && summary.ClinicalSnapshot is not null }),
    ];

    // ---- Templates ----

    public async Task<MedicalSummaryResult> TemplatesAsync(CancellationToken cancellationToken) =>
        Missing(Permissions.CrewRecordsGenerateSummary)
            ?? new MedicalSummaryResult(
                RecordDraftOutcome.Done, Templates: ViewOf(await store.TemplatesAsync(currentUser.UserId!.Value, cancellationToken)));

    public async Task<MedicalSummaryResult> SaveTemplateAsync(SummaryTemplateInput input, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsGenerateSummary) is { } missing)
        {
            return missing;
        }

        var access = CrewRecordAccess.Of(permissions);
        var errors = new FieldErrors();
        var name = RecordDraftRules.Text(input.Name, SummaryTemplate.NameMaxLength, SummaryFields.Name, errors);
        if (name is null && !errors.Has(SummaryFields.Name))
        {
            errors.Add(SummaryFields.Name, NameRequired);
        }

        var type = CrewRecordListQuery.Known(input.Type, SummaryFields.Type, SummaryCodes.Types, errors);
        if (type is null && !errors.Has(SummaryFields.Type))
        {
            errors.Add(SummaryFields.Type, SummaryRules.ChooseType);
        }
        else if (type is { } chosen && !SummaryRules.IsAvailable(chosen, access))
        {
            errors.Add(SummaryFields.Type, SummaryRules.TypeLocked);
        }

        var format = CrewRecordListQuery.Known(input.Format, SummaryFields.Format, SummaryCodes.Formats, errors);
        if (format is null && !errors.Has(SummaryFields.Format))
        {
            errors.Add(SummaryFields.Format, ChooseFormat);
        }

        var sections = SummaryRules.Sections(input.Sections, type, access, errors);
        if (!errors.IsEmpty)
        {
            return Invalid(errors, null);
        }

        var userId = currentUser.UserId!.Value;
        await using var session = await store.BeginAsync(cancellationToken);
        var templates = await session.LockTemplatesAsync(userId, cancellationToken);
        if (templates.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(SummaryFields.Name, NameTaken);
            return Invalid(errors, null);
        }

        if (templates.Count >= SummaryTemplate.MaxPerUser)
        {
            return new MedicalSummaryResult(RecordDraftOutcome.Conflict, Code: SummaryConflicts.TooManyTemplates);
        }

        session.Add(new SummaryTemplate { ClientId = session.ClientId, UserId = userId, Name = name!, Type = type!.Value, Sections = [.. sections], Format = format!.Value });
        await session.CommitAsync(cancellationToken);
        return await TemplatesAsync(cancellationToken);
    }

    public async Task<MedicalSummaryResult> DeleteTemplateAsync(int id, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsGenerateSummary) is { } missing)
        {
            return missing;
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if ((await session.LockTemplatesAsync(currentUser.UserId!.Value, cancellationToken)).SingleOrDefault(t => t.Id == id) is not { } template)
        {
            return MedicalSummaryResult.NotFound;
        }

        session.Remove(template);
        await session.CommitAsync(cancellationToken);
        return new MedicalSummaryResult(RecordDraftOutcome.Done);
    }

    private SummaryTemplatesView ViewOf(IReadOnlyList<SummaryTemplate> templates)
    {
        var access = CrewRecordAccess.Of(permissions);
        return new SummaryTemplatesView(
            [
                .. templates.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Select(t => new SummaryTemplateView(
                    t.Id, t.Name, SummaryCodes.Of(t.Type), SummaryCodes.Of(t.Sections.Where(s => !SummaryRules.IsLocked(s, access))), SummaryCodes.Of(t.Format),
                    SummaryRules.IsAvailable(t.Type, access))),
            ],
            SummaryTemplate.MaxPerUser);
    }

    // ---- Shared ----

    /// <summary>Without clinical access, the clinical rows aren't read at all.</summary>
    private async Task<SummaryFacts> FactsAsync(
        CrewRecordRow row, SummarySources sources, WorkingCalendar calendar, CrewRecordAccess access, CancellationToken cancellationToken) => new(
            row,
            await records.CertificatesAsync(row.CrewId, cancellationToken),
            sources.CurrentEntryId,
            calendar.DateOf,
            access.Clinical ? await records.HistoryAsync(row.CrewId, cancellationToken) : null,
            access.Clinical ? await records.ExaminationsAsync(row.CrewId, cancellationToken) : null,
            access.Clinical ? await records.FilesAsync(row.CrewId, cancellationToken) : null);

    private bool ReadsClinical(MedicalSummary summary) => CrewRecordAccess.Of(permissions).Clinical && summary.ClinicalSnapshot is not null;

    private async Task<bool> CanDownloadAsync(int id, int userId, CancellationToken cancellationToken) =>
        permissions.Has(Permissions.CrewRecordsGenerateSummary) || await store.IsSharedWithAsync(id, userId, cancellationToken);

    /// <summary>The first permission the user lacks, <c>view</c> before the others; signed out counts as lacking it.</summary>
    private MedicalSummaryResult? Missing(params string[] needed) =>
        needed.Prepend(Permissions.CrewRecordsView).FirstOrDefault(p => currentUser.UserId is null || !permissions.Has(p)) is { } code
            ? new MedicalSummaryResult(RecordDraftOutcome.Refused, MissingPermission: code)
            : null;

    private static MedicalSummaryResult Invalid(FieldErrors errors, int? crewId) =>
        new(RecordDraftOutcome.Invalid, crewId, Errors: errors.ToDictionary());

    private static string HashOf(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
