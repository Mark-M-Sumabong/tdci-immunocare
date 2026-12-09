using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.AttachmentFileTests;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Stage uploads (medical-request-detail.md, S6): who, when, Step 4's file checks, and the stage recorded.</summary>
public sealed class StageDocumentServiceTests
{
    private const int RequestId = 1949;
    private const int Uploader = 23;
    private const int AppointmentConfirmation = 6;
    private const int RadiologyReport = 8;

    private static StageRequestFacts Request(
        MedicalRequestStage stage = MedicalRequestStage.Approved, bool confirmed = false, int count = 2, bool checkedIn = false) =>
        new(RequestId, ClientId: 3, CrewMemberId: 458, stage, confirmed, count, checkedIn);

    private static readonly DocumentTypeFacts Radiology =
        new(RadiologyReport, StandardDocumentTypes.RadiologyReportCode, "Radiology Report", true, DocumentSensitivity.Clinical);

    private static (StageDocumentService Service, FakeStore Store, AttachmentServiceTests.FakeStorage Storage) Service(
        StageRequestFacts? request, bool canUpload = true, bool canApprove = false)
    {
        var store = new FakeStore(request);
        var storage = new AttachmentServiceTests.FakeStorage();
        var granted = new List<string>();
        if (canUpload)
        {
            granted.Add(Permissions.MedicalRequestsUploadDocuments);
        }

        if (canApprove)
        {
            granted.Add(Permissions.MedicalRequestsApprove);
        }

        var service = new StageDocumentService(
            store, storage, new AcceptAllScanner(), new FakeUser(Uploader), new FakePermissions([.. granted]), new ClinicScheduleTestData.FixedClock());
        return (service, store, storage);
    }

    private static StageDocumentUploadInput Upload(byte[]? bytes, string? typeId = "6", string? name = "../WellCare confirmation.PDF") =>
        new(bytes is null ? null : new MemoryStream(bytes), name, typeId);

    [Theory]
    [InlineData(MedicalRequestStage.Approved, false)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    public async Task AnUpload_IsCheckedStoredAndRecorded_AtTheClinicSchedulingStage(MedicalRequestStage stage, bool confirmed)
    {
        var (service, store, storage) = Service(Request(stage, confirmed), canApprove: true);

        var result = await service.UploadAsync(RequestId, Upload(Pdf()), CancellationToken.None);

        Assert.Equal(StageUploadOutcome.Uploaded, result.Outcome);
        Assert.Equal(458, result.CrewMemberId);
        var (attachment, recordedStage, max) = store.Added!.Value;
        Assert.Equal(("WellCare confirmation.pdf", "application/pdf", true, AppointmentConfirmation, DocumentStage.ClinicScheduling, AttachmentRules.MaxFilesPerRequest),
            (attachment.FileName, attachment.ContentType, attachment.IncludeInRequest, attachment.DocumentTypeId, recordedStage, max));
        Assert.True(storage.Files.ContainsKey(attachment.StorageKey));
        Assert.Equal((Uploader, true), store.AskedAs);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, false)]
    [InlineData(MedicalRequestStage.Scheduled, false)]
    [InlineData(MedicalRequestStage.InProgress, false)]
    public async Task OtherStages_TakeNoDocuments_AndNothingIsStored(MedicalRequestStage stage, bool confirmed)
    {
        var (service, store, storage) = Service(Request(stage, confirmed));

        var result = await service.UploadAsync(RequestId, Upload(Pdf()), CancellationToken.None);

        Assert.Equal((StageUploadOutcome.DocumentsClosed, StageDocumentCodes.DocumentsClosed, stage), (result.Outcome, result.Code, result.Status!.Value));
        Assert.Null(store.Added);
        Assert.Empty(storage.Files);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_IsRequestClosed_AndNothingIsStored(MedicalRequestStage stage)
    {
        var (service, store, storage) = Service(Request(stage, false));

        var result = await service.UploadAsync(RequestId, Upload(Pdf()), CancellationToken.None);

        Assert.Equal((StageUploadOutcome.DocumentsClosed, ClosedRequests.Code, stage), (result.Outcome, result.Code, result.Status!.Value));
        Assert.Null(store.Added);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task WithoutThePermission_NothingIsRead()
    {
        var (service, store, _) = Service(Request(), canUpload: false, canApprove: true);

        Assert.Equal(StageUploadOutcome.Forbidden, (await service.UploadAsync(RequestId, Upload(Pdf()), CancellationToken.None)).Outcome);
        Assert.Null(store.AskedAs);
    }

    [Fact]
    public async Task ARequestTheStoreDoesNotFind_IsNotFound()
    {
        var (service, _, _) = Service(null);

        Assert.Equal(StageUploadOutcome.NotFound, (await service.UploadAsync(RequestId, Upload(Pdf()), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Step4sFileChecks_Apply()
    {
        var (service, _, storage) = Service(Request());

        var missing = await service.UploadAsync(RequestId, Upload(null), CancellationToken.None);
        var empty = await service.UploadAsync(RequestId, Upload([]), CancellationToken.None);
        var notPdf = await service.UploadAsync(RequestId, Upload("plain text"u8.ToArray()), CancellationToken.None);
        var tooLarge = await service.UploadAsync(RequestId, Upload(Pdf(padding: (int)AttachmentRules.MaxFileBytes)), CancellationToken.None);

        Assert.Equal(
            [AttachmentErrorCodes.FileRequired, AttachmentErrorCodes.FileEmpty, AttachmentErrorCodes.FileType, AttachmentErrorCodes.FileTooLarge],
            new[] { missing, empty, notPdf, tooLarge }.Select(r => r.Code));
        Assert.All(new[] { missing, empty, notPdf, tooLarge }, r => Assert.Equal(StageUploadOutcome.Invalid, r.Outcome));
        Assert.Empty(storage.Files);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("99")]
    [InlineData("7")]
    public async Task TheDocumentType_MustBeAnActiveTypeOfTheClient(string? typeId)
    {
        var (service, _, _) = Service(Request());

        var result = await service.UploadAsync(RequestId, Upload(Pdf(), typeId), CancellationToken.None);

        Assert.Equal((StageUploadOutcome.Invalid, AttachmentErrorCodes.DocumentType), (result.Outcome, result.Code));
        Assert.Contains(AttachmentFields.DocumentTypeId, result.Errors!.Keys);
    }

    [Fact]
    public async Task TheFileLimit_CountsEveryStage()
    {
        var (service, _, _) = Service(Request(count: AttachmentRules.MaxFilesPerRequest));

        Assert.Equal(AttachmentErrorCodes.TooManyFiles, (await service.UploadAsync(RequestId, Upload(Pdf()), CancellationToken.None)).Code);
    }

    [Theory]
    [InlineData(StageStoreOutcome.Duplicate, StageUploadOutcome.Invalid)]
    [InlineData(StageStoreOutcome.TooMany, StageUploadOutcome.Invalid)]
    [InlineData(StageStoreOutcome.DocumentsClosed, StageUploadOutcome.DocumentsClosed)]
    [InlineData(StageStoreOutcome.NotFound, StageUploadOutcome.NotFound)]
    public async Task AStoreRefusal_DeletesTheStoredFileAgain(StageStoreOutcome refusal, StageUploadOutcome expected)
    {
        var (service, store, storage) = Service(Request());
        store.Refusal = refusal;

        var result = await service.UploadAsync(RequestId, Upload(Pdf()), CancellationToken.None);

        Assert.Equal(expected, result.Outcome);
        Assert.Empty(storage.Files);
        Assert.Single(storage.Deleted);
    }

    [Fact]
    public async Task TheDocumentTypes_AreOffered_ToAnUploaderWhoCanOpenTheRequest()
    {
        var (service, store, _) = Service(Request(MedicalRequestStage.Scheduled, confirmed: true));

        var types = await service.DocumentTypesAsync(RequestId, CancellationToken.None);

        Assert.Equal([new DocumentTypeView(AppointmentConfirmation, StandardDocumentTypes.AppointmentConfirmationCode, "Appointment Confirmation")], types);
        Assert.Equal((Uploader, false), store.AskedAs);
    }

    [Fact]
    public async Task TheDocumentTypes_AreNotOffered_WithoutThePermission_OrForARequestTheViewerCantOpen()
    {
        Assert.Null(await Service(Request(), canUpload: false).Service.DocumentTypesAsync(RequestId, CancellationToken.None));
        Assert.Null(await Service(null).Service.DocumentTypesAsync(RequestId, CancellationToken.None));
    }

    // ---- Clinical types (M5, M6) ----

    [Theory]
    [InlineData(MedicalRequestStage.Approved, false)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    public async Task AClinicalType_IsNeitherOfferedNorAccepted_AtClinicScheduling(MedicalRequestStage stage, bool confirmed)
    {
        var (service, store, storage) = Service(Request(stage, confirmed));

        var types = await service.DocumentTypesAsync(RequestId, CancellationToken.None);
        var result = await service.UploadAsync(RequestId, Upload(Pdf(), typeId: "8"), CancellationToken.None);

        Assert.DoesNotContain(types!, t => t.Clinical);
        Assert.Equal((StageUploadOutcome.Invalid, AttachmentErrorCodes.DocumentType), (result.Outcome, result.Code));
        Assert.Null(store.Added);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task OnceCheckedIn_AClinicalType_IsOfferedWithItsFlag_AndUploadedToTheExamination()
    {
        var (service, store, _) = Service(Request(MedicalRequestStage.InProgress, checkedIn: true));

        var types = await service.DocumentTypesAsync(RequestId, CancellationToken.None);
        var result = await service.UploadAsync(RequestId, Upload(Pdf(), typeId: "8"), CancellationToken.None);

        Assert.Equal([false, true], types!.Select(t => t.Clinical));
        Assert.Equal(StageUploadOutcome.Uploaded, result.Outcome);
        Assert.Equal((RadiologyReport, DocumentStage.MedicalExamination), (store.Added!.Value.Attachment.DocumentTypeId, store.Added.Value.Stage));
    }

    [Fact]
    public void TheClinicalFlag_IsOnlySent_ForAClinicalType()
    {
        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        Assert.Equal("""{"id":6,"code":"APPOINTMENT_CONFIRMATION","name":"Appointment Confirmation"}""",
            System.Text.Json.JsonSerializer.Serialize(new DocumentTypeView(6, "APPOINTMENT_CONFIRMATION", "Appointment Confirmation"), web));
        Assert.Contains("\"clinical\":true", System.Text.Json.JsonSerializer.Serialize(Radiology.View, web));
    }

    private sealed class FakeStore(StageRequestFacts? request) : IStageDocumentStore
    {
        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public (NewAttachment Attachment, string Stage, int MaxFiles)? Added { get; private set; }

        public StageStoreOutcome Refusal { get; set; } = StageStoreOutcome.Done;

        public Task<StageRequestFacts?> GetRequestAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult(request?.Id == requestId ? request : null);
        }

        public Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
            Task.FromResult(documentTypeId switch
            {
                AppointmentConfirmation => new DocumentTypeFacts(AppointmentConfirmation, StandardDocumentTypes.AppointmentConfirmationCode, "Appointment Confirmation", true),
                7 => new DocumentTypeFacts(7, "OLD", "Retired", false),
                RadiologyReport => Radiology,
                _ => null,
            });

        public Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentTypeFacts>>(
                [new DocumentTypeFacts(AppointmentConfirmation, StandardDocumentTypes.AppointmentConfirmationCode, "Appointment Confirmation", true), Radiology]);

        public Task<StageStoreResult> AddAsync(int requestId, NewAttachment attachment, string stage, int maxFiles, CancellationToken cancellationToken)
        {
            if (Refusal != StageStoreOutcome.Done)
            {
                return Task.FromResult(new StageStoreResult(Refusal, Status: MedicalRequestStage.InProgress));
            }

            Added = (attachment, stage, maxFiles);
            return Task.FromResult(new StageStoreResult(
                StageStoreOutcome.Done,
                new StageDocumentUploaded(301, attachment.FileName, "Appointment Confirmation", attachment.ContentType, attachment.SizeBytes, stage, DateTimeOffset.UnixEpoch)));
        }
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(params string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }
}
