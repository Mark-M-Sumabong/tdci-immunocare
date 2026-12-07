using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.AttachmentFileTests;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Step 4's attachment service (uploads, changes, deletes, content, required documents) and the review save.</summary>
public sealed class AttachmentServiceTests
{
    private const int DraftId = 2001;
    private const int ClientId = 3;
    private const int CrewMemberId = 55;
    private const int PackageId = 9;

    internal static readonly DocumentTypeFacts CrewInfo = new(1, StandardDocumentTypes.CrewInformationSheetCode, "Crew Information Sheet", true);
    internal static readonly DocumentTypeFacts Passport = new(3, StandardDocumentTypes.ValidIdPassportCode, "Valid ID / Passport", true);
    internal static readonly DocumentTypeFacts Retired = new(8, "RETIRED", "Retired type", false);

    internal sealed class FakeStore : IAttachmentStore
    {
        public AttachmentDraftFacts? Draft { get; set; } = new(DraftId, ClientId, CrewMemberId, true, PackageId, 0);

        public List<DocumentTypeFacts> Types { get; } = [CrewInfo, Passport, Retired];

        public List<DocumentTypeFacts> Required { get; } = [CrewInfo, Passport];

        public List<StoredAttachment> Attachments { get; } = [];

        public AttachmentStoreOutcome? AddOutcome { get; set; }

        public Exception? AddThrows { get; set; }

        public AttachmentStoreOutcome UpdateOutcome { get; set; } = AttachmentStoreOutcome.Done;

        public AttachmentStoreOutcome DeleteOutcome { get; set; } = AttachmentStoreOutcome.Done;

        public DraftUpdateOutcome RemarksOutcome { get; set; } = new(DraftSaveOutcome.Saved, new DraftSaved(DraftId, "MR-2026-002001", MedicalRequestStage.Draft, 12));

        public NewAttachment? Added { get; private set; }

        public (uint Version, int? TypeId, bool? Include)? Updated { get; private set; }

        public (uint Version, string? Remarks)? SavedRemarks { get; private set; }

        public Task<AttachmentDraftFacts?> GetDraftAsync(int draftId, CancellationToken cancellationToken) => Task.FromResult(Draft);

        public Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentTypeFacts>>(Types.Where(t => t.IsActive).ToList());

        public Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
            Task.FromResult(Types.Find(t => t.Id == documentTypeId));

        public Task<IReadOnlyList<DocumentTypeFacts>> ListRequiredDocumentTypesAsync(int packageId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentTypeFacts>>(packageId == PackageId ? Required : []);

        public Task<IReadOnlyList<StoredAttachment>> ListAsync(int draftId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StoredAttachment>>(Attachments);

        public Task<StoredAttachment?> GetAsync(int draftId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult(Attachments.Find(a => a.Id == attachmentId));

        public Task<AttachmentStoreResult> AddAsync(int draftId, NewAttachment attachment, int maxFiles, CancellationToken cancellationToken)
        {
            if (AddThrows is not null)
            {
                throw AddThrows;
            }

            Added = attachment;
            if (AddOutcome is { } outcome)
            {
                return Task.FromResult(new AttachmentStoreResult(outcome));
            }

            var type = Types.Single(t => t.Id == attachment.DocumentTypeId);
            var stored = new StoredAttachment(
                100 + Attachments.Count, attachment.FileName, attachment.ContentType, attachment.SizeBytes, type, attachment.IncludeInRequest,
                DateTimeOffset.UnixEpoch, 1, attachment.StorageKey);
            Attachments.Add(stored);
            return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.Done, stored));
        }

        public Task<AttachmentStoreResult> UpdateAsync(
            int draftId, int attachmentId, uint version, int? documentTypeId, bool? includeInRequest, CancellationToken cancellationToken)
        {
            Updated = (version, documentTypeId, includeInRequest);
            var current = Attachments.Find(a => a.Id == attachmentId)!;
            var changed = current with
            {
                DocumentType = documentTypeId is int id ? Types.Single(t => t.Id == id) : current.DocumentType,
                IncludeInRequest = includeInRequest ?? current.IncludeInRequest,
                Version = current.Version + 1,
            };
            return Task.FromResult(UpdateOutcome == AttachmentStoreOutcome.Done
                ? new AttachmentStoreResult(AttachmentStoreOutcome.Done, changed)
                : new AttachmentStoreResult(UpdateOutcome));
        }

        public Task<AttachmentStoreOutcome> DeleteAsync(int draftId, int attachmentId, CancellationToken cancellationToken) => Task.FromResult(DeleteOutcome);

        public Task<DraftUpdateOutcome> UpdateRemarksAsync(int draftId, uint version, string? remarks, CancellationToken cancellationToken)
        {
            SavedRemarks = (version, remarks);
            return Task.FromResult(RemarksOutcome);
        }

        public StoredAttachment Attach(DocumentTypeFacts type, bool include = true, int id = 0)
        {
            var stored = new StoredAttachment(id == 0 ? 100 + Attachments.Count : id, "file.pdf", "application/pdf", 100, type, include, DateTimeOffset.UnixEpoch, 7, $"{ClientId}/2026/02/key{Attachments.Count}");
            Attachments.Add(stored);
            return stored;
        }
    }

    internal sealed class FakeStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public List<string> Deleted { get; } = [];

        public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            Files[key] = copy.ToArray();
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);

        public Task<bool> TryDeleteAsync(string key, CancellationToken cancellationToken)
        {
            Deleted.Add(key);
            Files.Remove(key);
            return Task.FromResult(true);
        }
    }

    private sealed class RefusingScanner : IAttachmentScanner
    {
        public Task<bool> IsCleanAsync(Stream content, string contentType, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private static readonly DateTimeOffset Now = new(2026, 2, 20, 1, 10, 0, TimeSpan.Zero);

    private static AttachmentService Service(FakeStore store, FakeStorage storage, IAttachmentScanner? scanner = null) =>
        new(store, storage, scanner ?? new AcceptAllScanner(), new ClinicScheduleTestData.FixedClock(Now));

    private static AttachmentUploadInput Upload(byte[]? bytes, string? name = "Crew Information Sheet.pdf", string? typeId = "1", string? include = null) =>
        new(bytes is null ? null : new MemoryStream(bytes), name, typeId, include);

    private static void AssertInvalid(AttachmentResult result, string field, string code)
    {
        Assert.Equal(AttachmentOutcome.Invalid, result.Outcome);
        Assert.Equal(code, result.Code);
        Assert.True(result.Errors!.ContainsKey(field), string.Join(",", result.Errors.Keys));
    }

    [Fact]
    public async Task An_upload_is_checked_stored_and_recorded()
    {
        var store = new FakeStore();
        var storage = new FakeStorage();
        var bytes = Pdf();

        var result = await Service(store, storage).UploadAsync(DraftId, Upload(bytes, "../secret/Crew Info.PDF"), CancellationToken.None);

        Assert.Equal(AttachmentOutcome.Saved, result.Outcome);
        var added = store.Added!;
        Assert.Equal("Crew Info.pdf", added.FileName);
        Assert.Equal("application/pdf", added.ContentType);
        Assert.Equal(bytes.Length, added.SizeBytes);
        Assert.Equal(64, added.Sha256.Length);
        Assert.True(added.IncludeInRequest);
        Assert.StartsWith($"{ClientId}/2026/02/", added.StorageKey, StringComparison.Ordinal);
        Assert.DoesNotContain("Crew", added.StorageKey, StringComparison.Ordinal);
        Assert.Equal(bytes, storage.Files[added.StorageKey]);
        Assert.Equal("Crew Info.pdf", result.Attachment!.FileName);
    }

    [Fact]
    public async Task Each_upload_gets_its_own_storage_key()
    {
        var store = new FakeStore();
        var storage = new FakeStorage();
        await Service(store, storage).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None);
        await Service(store, storage).UploadAsync(DraftId, Upload(Jpeg(), "a.jpg", "3"), CancellationToken.None);
        Assert.Equal(2, storage.Files.Count);
    }

    [Fact]
    public async Task Include_in_request_can_be_turned_off_at_upload()
    {
        var store = new FakeStore();
        await Service(store, new FakeStorage()).UploadAsync(DraftId, Upload(Png(), "a.png", include: "false"), CancellationToken.None);
        Assert.False(store.Added!.IncludeInRequest);
    }

    [Fact]
    public async Task Another_users_draft_or_a_missing_one_is_not_found()
    {
        var store = new FakeStore { Draft = null };
        var result = await Service(store, new FakeStorage()).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None);
        Assert.Equal(AttachmentOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task A_request_that_is_no_longer_a_draft_takes_no_files()
    {
        var store = new FakeStore { Draft = new(DraftId, ClientId, CrewMemberId, false, PackageId, 0) };
        var result = await Service(store, new FakeStorage()).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None);
        Assert.Equal(AttachmentOutcome.NotADraft, result.Outcome);
    }

    [Fact]
    public async Task A_missing_file_and_an_empty_file_are_refused()
    {
        AssertInvalid(await Service(new FakeStore(), new FakeStorage()).UploadAsync(DraftId, Upload(null), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.FileRequired);
        AssertInvalid(await Service(new FakeStore(), new FakeStorage()).UploadAsync(DraftId, Upload([]), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.FileEmpty);
    }

    [Fact]
    public async Task A_file_over_10_MB_is_refused_and_one_of_exactly_10_MB_is_not()
    {
        var storage = new FakeStorage();
        var tooLarge = Pdf(padding: (int)AttachmentRules.MaxFileBytes);
        AssertInvalid(await Service(new FakeStore(), storage).UploadAsync(DraftId, Upload(tooLarge), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.FileTooLarge);
        Assert.Empty(storage.Files);

        var exact = Pdf(padding: (int)AttachmentRules.MaxFileBytes - Pdf().Length);
        Assert.Equal(AttachmentRules.MaxFileBytes, exact.Length);
        var result = await Service(new FakeStore(), storage).UploadAsync(DraftId, Upload(exact), CancellationToken.None);
        Assert.Equal(AttachmentOutcome.Saved, result.Outcome);
    }

    [Fact]
    public async Task The_eleventh_file_is_refused()
    {
        var store = new FakeStore { Draft = new(DraftId, ClientId, CrewMemberId, true, PackageId, AttachmentRules.MaxFilesPerRequest) };
        var storage = new FakeStorage();
        AssertInvalid(await Service(store, storage).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.TooManyFiles);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task When_parallel_uploads_reach_the_limit_first_the_stored_file_is_removed()
    {
        var store = new FakeStore { AddOutcome = AttachmentStoreOutcome.TooMany };
        var storage = new FakeStorage();
        AssertInvalid(await Service(store, storage).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.TooManyFiles);
        Assert.Empty(storage.Files);
        Assert.Single(storage.Deleted);
    }

    [Fact]
    public async Task The_same_file_twice_is_refused_and_not_kept()
    {
        var store = new FakeStore { AddOutcome = AttachmentStoreOutcome.Duplicate };
        var storage = new FakeStorage();
        AssertInvalid(await Service(store, storage).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.FileDuplicate);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task If_recording_fails_the_stored_file_is_removed_and_the_error_kept()
    {
        var store = new FakeStore { AddThrows = new InvalidOperationException("database down") };
        var storage = new FakeStorage();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(store, storage).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None));
        Assert.Empty(storage.Files);
        Assert.Single(storage.Deleted);
    }

    [Theory]
    [InlineData(null, AttachmentMessages.ChooseDocumentType)]
    [InlineData("", AttachmentMessages.ChooseDocumentType)]
    [InlineData("abc", AttachmentMessages.DocumentTypeUnavailable)]
    [InlineData("-1", AttachmentMessages.DocumentTypeUnavailable)]
    [InlineData("99", AttachmentMessages.DocumentTypeUnavailable)]
    [InlineData("8", AttachmentMessages.DocumentTypeUnavailable)]
    public async Task The_document_type_must_be_an_active_type_of_the_client(string? typeId, string message)
    {
        var result = await Service(new FakeStore(), new FakeStorage()).UploadAsync(DraftId, Upload(Pdf(), typeId: typeId), CancellationToken.None);
        AssertInvalid(result, AttachmentFields.DocumentTypeId, AttachmentErrorCodes.DocumentType);
        Assert.Equal(message, result.Errors![AttachmentFields.DocumentTypeId][0]);
    }

    [Fact]
    public async Task Include_in_request_must_be_true_or_false()
    {
        AssertInvalid(await Service(new FakeStore(), new FakeStorage()).UploadAsync(DraftId, Upload(Pdf(), include: "yes"), CancellationToken.None),
            AttachmentFields.IncludeInRequest, AttachmentErrorCodes.Invalid);
    }

    [Fact]
    public async Task A_program_renamed_to_pdf_is_refused_and_not_stored()
    {
        var storage = new FakeStorage();
        AssertInvalid(await Service(new FakeStore(), storage).UploadAsync(DraftId, Upload(Exe(), "invoice.pdf"), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.FileType);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task A_damaged_or_password_protected_pdf_is_refused()
    {
        AssertInvalid(await Service(new FakeStore(), new FakeStorage()).UploadAsync(DraftId, Upload(Pdf("/Encrypt 3 0 R")), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.FileCorrupt);
    }

    [Fact]
    public async Task A_file_the_scanner_refuses_is_not_stored()
    {
        var storage = new FakeStorage();
        AssertInvalid(await Service(new FakeStore(), storage, new RefusingScanner()).UploadAsync(DraftId, Upload(Pdf()), CancellationToken.None),
            AttachmentFields.File, AttachmentErrorCodes.FileRejected);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task A_change_needs_the_attachments_version()
    {
        var store = new FakeStore();
        var attachment = store.Attach(CrewInfo);
        var result = await Service(store, new FakeStorage()).UpdateAsync(DraftId, attachment.Id, new AttachmentChangeInput(null, null, false), CancellationToken.None);
        AssertInvalid(result, AttachmentFields.Version, AttachmentErrorCodes.Invalid);
    }

    [Fact]
    public async Task The_type_and_include_flag_can_be_changed()
    {
        var store = new FakeStore();
        var attachment = store.Attach(CrewInfo);
        var result = await Service(store, new FakeStorage()).UpdateAsync(
            DraftId, attachment.Id, new AttachmentChangeInput(7, Passport.Id, false), CancellationToken.None);
        Assert.Equal(AttachmentOutcome.Saved, result.Outcome);
        Assert.Equal((7u, (int?)Passport.Id, (bool?)false), store.Updated);
        Assert.Equal(Passport.Code, result.Attachment!.DocumentType.Code);
    }

    [Fact]
    public async Task An_inactive_type_can_be_kept_but_not_newly_chosen()
    {
        var store = new FakeStore();
        var kept = store.Attach(Retired);
        Assert.Equal(AttachmentOutcome.Saved, (await Service(store, new FakeStorage()).UpdateAsync(
            DraftId, kept.Id, new AttachmentChangeInput(7, Retired.Id, true), CancellationToken.None)).Outcome);

        var other = store.Attach(CrewInfo);
        AssertInvalid(await Service(store, new FakeStorage()).UpdateAsync(
            DraftId, other.Id, new AttachmentChangeInput(7, Retired.Id, null), CancellationToken.None),
            AttachmentFields.DocumentTypeId, AttachmentErrorCodes.DocumentType);
    }

    [Fact]
    public async Task A_stale_attachment_version_is_reported()
    {
        var store = new FakeStore { UpdateOutcome = AttachmentStoreOutcome.StaleVersion };
        var attachment = store.Attach(CrewInfo);
        var result = await Service(store, new FakeStorage()).UpdateAsync(DraftId, attachment.Id, new AttachmentChangeInput(6, null, false), CancellationToken.None);
        Assert.Equal(AttachmentOutcome.StaleVersion, result.Outcome);
    }

    [Fact]
    public async Task Changing_an_unknown_attachment_is_not_found()
    {
        var result = await Service(new FakeStore(), new FakeStorage()).UpdateAsync(DraftId, 404, new AttachmentChangeInput(1, null, false), CancellationToken.None);
        Assert.Equal(AttachmentOutcome.NotFound, result.Outcome);
    }

    [Theory]
    [InlineData(AttachmentStoreOutcome.Done, AttachmentDeleteOutcome.Deleted)]
    [InlineData(AttachmentStoreOutcome.NotFound, AttachmentDeleteOutcome.NotFound)]
    [InlineData(AttachmentStoreOutcome.NotADraft, AttachmentDeleteOutcome.NotADraft)]
    public async Task Deleting_reports_the_stores_outcome(AttachmentStoreOutcome stored, AttachmentDeleteOutcome expected)
    {
        var store = new FakeStore { DeleteOutcome = stored };
        Assert.Equal(expected, await Service(store, new FakeStorage()).DeleteAsync(DraftId, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Content_is_opened_only_when_asked_and_carries_the_crew_member_for_the_access_log()
    {
        var store = new FakeStore();
        var storage = new FakeStorage();
        var attachment = store.Attach(CrewInfo);
        storage.Files[attachment.StorageKey] = Pdf();

        var content = await Service(store, storage).GetContentAsync(DraftId, attachment.Id, CancellationToken.None);

        Assert.NotNull(content);
        Assert.Equal(CrewMemberId, content.CrewMemberId);
        Assert.Equal("application/pdf", content.ContentType);
        await using var stream = await content.OpenAsync(CancellationToken.None);
        Assert.Equal(Pdf().Length, stream!.Length);
    }

    [Fact]
    public async Task Content_of_an_unknown_or_deleted_attachment_is_not_found()
    {
        Assert.Null(await Service(new FakeStore(), new FakeStorage()).GetContentAsync(DraftId, 1, CancellationToken.None));
        Assert.Null(await Service(new FakeStore { Draft = null }, new FakeStorage()).GetContentAsync(DraftId, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Required_documents_count_only_included_attachments_of_the_required_types()
    {
        var store = new FakeStore();
        store.Attach(CrewInfo);
        store.Attach(Passport, include: false);
        store.Attach(Retired);

        var required = (await Service(store, new FakeStorage()).GetRequiredDocumentsAsync(DraftId, CancellationToken.None))!;

        Assert.Equal(2, required.RequiredCount);
        Assert.Equal(1, required.AttachedCount);
        Assert.Equal([Passport.Code], required.Missing.Select(m => m.Code));
    }

    [Fact]
    public async Task Without_a_package_nothing_is_required()
    {
        var store = new FakeStore { Draft = new(DraftId, ClientId, CrewMemberId, true, null, 0) };
        var required = (await Service(store, new FakeStorage()).GetRequiredDocumentsAsync(DraftId, CancellationToken.None))!;
        Assert.Equal(0, required.RequiredCount);
        Assert.Empty(required.Missing);
    }

    [Fact]
    public async Task Document_types_list_only_active_ones()
    {
        var types = await Service(new FakeStore(), new FakeStorage()).ListDocumentTypesAsync(CancellationToken.None);
        Assert.DoesNotContain(types, t => t.Code == Retired.Code);
    }

    // The review save (PUT .../review).

    private sealed class FixedReadiness(ReadinessResult? result) : ISubmissionReadiness
    {
        public List<string?> CheckedRemarks { get; } = [];

        public Task<ReadinessResult?> CheckAsync(int draftId, CancellationToken cancellationToken) => Task.FromResult(result);

        public Task<ReadinessResult?> CheckAsync(int draftId, string? remarks, CancellationToken cancellationToken)
        {
            CheckedRemarks.Add(remarks);
            return Task.FromResult(result);
        }
    }

    private static readonly ReadinessResult Ready = new(true, [ReadinessRuleResult.Pass(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails)]);

    private static readonly ReadinessResult NotReady = new(false,
    [
        new(ReadinessRuleKeys.RequiredDocuments, ReadinessSteps.ReviewAttach, false, "Attach the required documents: Valid ID / Passport."),
    ]);

    [Fact]
    public async Task The_review_needs_a_mode_and_a_version_and_remarks_within_500()
    {
        var result = await new ReviewDraftService(new FakeStore(), new FixedReadiness(Ready))
            .UpdateAsync(DraftId, new ReviewInput(null, "later", new string('x', 501)), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Invalid, result.Result.Outcome);
        Assert.Equal([AttachmentFields.Mode, AttachmentFields.Remarks, AttachmentFields.Version], result.Result.Errors!.Keys.Order());
    }

    [Fact]
    public async Task Save_as_draft_saves_the_trimmed_remarks_whatever_the_readiness()
    {
        var store = new FakeStore();
        var result = await new ReviewDraftService(store, new FixedReadiness(NotReady))
            .UpdateAsync(DraftId, new ReviewInput(11, "draft", "  Send results to HR.  "), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, result.Result.Outcome);
        Assert.Equal((11u, "Send results to HR."), store.SavedRemarks);
        Assert.False(result.Readiness!.Ready);
    }

    [Fact]
    public async Task Blank_remarks_are_stored_as_none()
    {
        var store = new FakeStore();
        await new ReviewDraftService(store, new FixedReadiness(Ready)).UpdateAsync(DraftId, new ReviewInput(11, "draft", "   "), CancellationToken.None);
        Assert.Equal((11u, (string?)null), store.SavedRemarks);
    }

    [Fact]
    public async Task Next_is_refused_and_nothing_saved_while_a_rule_fails()
    {
        var store = new FakeStore();
        var readiness = new FixedReadiness(NotReady);
        var result = await new ReviewDraftService(store, readiness).UpdateAsync(DraftId, new ReviewInput(11, "advance", "Note"), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Result.Outcome);
        Assert.Equal(["Attach the required documents: Valid ID / Passport."], result.Result.Errors![AttachmentFields.Readiness]);
        Assert.Same(NotReady, result.Readiness);
        Assert.Null(store.SavedRemarks);
        Assert.Equal(["Note"], readiness.CheckedRemarks);
    }

    [Fact]
    public async Task Next_saves_when_every_rule_passes()
    {
        var store = new FakeStore();
        var result = await new ReviewDraftService(store, new FixedReadiness(Ready)).UpdateAsync(DraftId, new ReviewInput(11, "advance", null), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, result.Result.Outcome);
        Assert.True(result.Readiness!.Ready);
        Assert.NotNull(store.SavedRemarks);
    }

    [Fact]
    public async Task The_review_of_a_missing_draft_or_a_submitted_request_is_refused()
    {
        Assert.Equal(DraftSaveOutcome.NotFound, (await new ReviewDraftService(new FakeStore { Draft = null }, new FixedReadiness(Ready))
            .UpdateAsync(DraftId, new ReviewInput(1, "draft", null), CancellationToken.None)).Result.Outcome);
        Assert.Equal(DraftSaveOutcome.NotADraft, (await new ReviewDraftService(
                new FakeStore { Draft = new(DraftId, ClientId, CrewMemberId, false, null, 0) }, new FixedReadiness(Ready))
            .UpdateAsync(DraftId, new ReviewInput(1, "draft", null), CancellationToken.None)).Result.Outcome);
    }

    [Fact]
    public async Task A_stale_version_on_the_review_is_reported()
    {
        var store = new FakeStore { RemarksOutcome = new(DraftSaveOutcome.StaleVersion) };
        var result = await new ReviewDraftService(store, new FixedReadiness(Ready)).UpdateAsync(DraftId, new ReviewInput(3, "draft", "x"), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.StaleVersion, result.Result.Outcome);
        Assert.Null(result.Readiness);
    }
}
