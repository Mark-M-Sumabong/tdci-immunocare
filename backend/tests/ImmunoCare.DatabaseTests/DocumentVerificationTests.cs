using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Document verification, Module 2 (medical-request-document-verification.md): the snapshot at submission, the review
/// commands and the approval gate on a real PostgreSQL as the API's runtime account, the append-only review history,
/// and the backfill run twice.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DocumentVerificationTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int deploymentId;
    private DateOnly joiningDate;
    private int vesselId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int medicalOfficerId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        // The planned deployment that joins last: the flag-state request is booked before its joining date.
        deploymentId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "CrewDeployments" WHERE "ClientId" = {demo} AND "Status" = 'Planned' ORDER BY "JoiningDate" DESC, "Id" LIMIT 1""");
        joiningDate = DateOnly.FromDateTime(await database.ScalarAsync<DateTime>($"""SELECT "JoiningDate"::timestamp FROM "CrewDeployments" WHERE "Id" = {deploymentId}"""));
        crewMemberId = await database.ScalarAsync<int>($"""SELECT "CrewMemberId" FROM "CrewDeployments" WHERE "Id" = {deploymentId}""");
        vesselId = await database.ScalarAsync<int>($"""SELECT "VesselId" FROM "CrewDeployments" WHERE "Id" = {deploymentId}""");
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"verify.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Verify {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Thursday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Thursday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (262 + weeks));
        while (date.DayOfWeek != DayOfWeek.Thursday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static DateOnly NextThursday(DateOnly from)
    {
        var date = from;
        while (date.DayOfWeek != DayOfWeek.Thursday || (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1))
        {
            date = date.AddDays(1);
        }

        return date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private async Task<int> TypeIdAsync(string code) =>
        await database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");

    private static string NewKey() => Guid.NewGuid().ToString();

    private static readonly string[] Standard =
    [
        StandardDocumentTypes.RequestFormPemeCode, StandardDocumentTypes.InitialRequirementsChecklistCode,
        StandardDocumentTypes.CrewInformationSheetCode, StandardDocumentTypes.ValidIdPassportCode,
        StandardDocumentTypes.PreviousMedicalRecordCode,
    ];

    /// <summary>
    /// A PEME request of the demo user, submitted with the four Required types and the previous record; without a
    /// deployment (far in the future), or with the deployment (two weeks ahead, before it joins).
    /// </summary>
    private async Task<int> SubmittedRequestAsync(int week, bool withDeployment = false)
    {
        var day = withDeployment ? NextThursday(ManilaToday().AddDays(14)) : Thursday(week);
        Assert.True(!withDeployment || day < joiningDate, "The deployment joins too soon for the test.");
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, withDeployment ? deploymentId : null, "Standard", unitId, ManilaToday().AddDays(2000), null),
            CancellationToken.None);
        var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, day, "09:00", null), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, schedule.Result.Outcome);
        foreach (var code in Standard)
        {
            var uploaded = await provider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
                created.Saved.Id,
                new AttachmentUploadInput(new MemoryStream(Pdf($"{code}-{Guid.NewGuid():N}")), $"{code}.pdf", (await TypeIdAsync(code)).ToString(), null),
                CancellationToken.None);
            Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
        }

        var submitted = await provider.GetRequiredService<ISubmitMedicalRequests>().SubmitAsync(
            created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true, "Another test request"), NewKey(), CancellationToken.None);
        Assert.Equal(SubmitOutcome.Submitted, submitted.Outcome);
        return created.Saved.Id;
    }

    private DocumentReviewService Reviews(IServiceProvider provider, params string[] granted) => new(
        provider.GetRequiredService<IDocumentReviewStore>(), provider.GetRequiredService<IFileStorage>(), provider.GetRequiredService<IAttachmentScanner>(),
        provider.GetRequiredService<ICurrentUser>(), new Granted([Permissions.MedicalRequestsApprove, .. granted]), TimeProvider.System);

    private async Task<ReviewResult> VerifyAsync(int requestId, int attachmentId, int userId, string? key = null)
    {
        await using var scope = Demo(userId);
        return await Reviews(scope.ServiceProvider, Permissions.MedicalRequestsVerifyDocuments).VerifyAsync(
            requestId, attachmentId, new VerifyDocumentInput(await AttachmentVersionAsync(attachmentId), null), key ?? NewKey(), CancellationToken.None);
    }

    private async Task<DecideResult> ApproveAsync(int requestId)
    {
        await using var scope = Demo(medicalOfficerId);
        var provider = scope.ServiceProvider;
        var version = await database.ScalarAsync<long>($"""SELECT "xmin"::text::bigint FROM "MedicalRequests" WHERE "Id" = {requestId}""");
        return await new RequestDecisionService(
                provider.GetRequiredService<IRequestDecisionStore>(), provider.GetRequiredService<ICurrentUser>(),
                new Granted(Permissions.MedicalRequestsApprove), TimeProvider.System)
            .ApproveAsync(requestId, new ApproveInput((uint)version, null), NewKey(), CancellationToken.None);
    }

    private async Task<uint> AttachmentVersionAsync(int attachmentId) =>
        (uint)await database.ScalarAsync<long>($"""SELECT "xmin"::text::bigint FROM "MedicalRequestAttachments" WHERE "Id" = {attachmentId}""");

    private async Task<int> AttachmentAsync(int requestId, string code) => await database.ScalarAsync<int>($"""
        SELECT max(a."Id") FROM "MedicalRequestAttachments" a JOIN "DocumentTypes" t ON t."Id" = a."DocumentTypeId"
        WHERE a."MedicalRequestId" = {requestId} AND t."Code" = '{code}'
        """);

    private async Task<IReadOnlyList<int>> RequiredAttachmentsAsync(int requestId)
    {
        var ids = new List<int>();
        foreach (var code in Standard.Take(4))
        {
            ids.Add(await AttachmentAsync(requestId, code));
        }

        return ids;
    }

    // ---- Submission (D1, D2) ----

    [DatabaseFact]
    public async Task Submission_WritesTheSnapshot_AndStartsTheReview_AndAFlagStateDecidesTheCondition()
    {
        var unknown = await SubmittedRequestAsync(1);
        Assert.Equal(
            "REQUEST_FORM_PEME:Required:Applies,INITIAL_REQUIREMENTS_CHECKLIST:Required:Applies,CREW_INFO_SHEET:Required:Applies,"
            + "PREVIOUS_MEDICAL_RECORD:Optional:Applies,VALID_ID_PASSPORT:Required:Applies,VACCINATION_RECORD:Conditional:Unknown",
            await database.ScalarAsync<string>($"""
                SELECT string_agg(t."Code" || ':' || q."Level" || ':' || q."Evaluation", ',' ORDER BY q."SortOrder")
                FROM "MedicalRequestDocumentRequirements" q JOIN "DocumentTypes" t ON t."Id" = q."DocumentTypeId"
                WHERE q."MedicalRequestId" = {unknown} AND NOT q."Backfilled"
                """));
        Assert.Equal("PendingReview:5", await database.ScalarAsync<string>($"""
            SELECT string_agg(DISTINCT "VerificationStatus", ',') || ':' || count(*) FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {unknown}
            """));

        // The vessel flagged in Panama: the vaccination record applies. The flag is put back afterwards.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Vessels" SET "FlagState" = 'PA' WHERE "Id" = {vesselId}"""));
        try
        {
            var panama = await SubmittedRequestAsync(2, withDeployment: true);
            Assert.Equal("Applies", await database.ScalarAsync<string>($"""
                SELECT q."Evaluation" FROM "MedicalRequestDocumentRequirements" q JOIN "DocumentTypes" t ON t."Id" = q."DocumentTypeId"
                WHERE q."MedicalRequestId" = {panama} AND t."Code" = 'VACCINATION_RECORD'
                """));

            // D4: a Conditional requirement that applies blocks approval while it is missing.
            var refused = await ApproveAsync(panama);
            Assert.Contains(new UnverifiedRequirement("Vaccination Record", UnverifiedStates.Missing), refused.Missing!);
        }
        finally
        {
            await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Vessels" SET "FlagState" = NULL WHERE "Id" = {vesselId}""");
        }
    }

    // ---- Approval (D4) ----

    [DatabaseFact]
    public async Task Approval_IsRefused_UntilEveryRequiredDocumentIsVerified_ByAnotherUser()
    {
        var id = await SubmittedRequestAsync(3);

        var refused = await ApproveAsync(id);
        Assert.Equal((DecideOutcome.DocumentsNotVerified, DecisionCodes.DocumentsNotVerified), (refused.Outcome, refused.Code));
        Assert.Equal(
            ["Request Form (PEME)", "Initial Requirements Checklist", "Crew Information Sheet", "Valid ID / Passport"],
            refused.Missing!.Select(m => m.DocumentType));
        Assert.All(refused.Missing!, m => Assert.Equal(UnverifiedStates.PendingReview, m.State));

        // D3: the uploader can't verify their own upload.
        var required = await RequiredAttachmentsAsync(id);
        var own = await VerifyAsync(id, required[0], database.DemoUserId);
        Assert.Equal((ReviewOutcome.Forbidden, ReviewCodes.OwnUpload), (own.Outcome, own.Code));

        foreach (var attachment in required)
        {
            Assert.Equal(ReviewOutcome.Done, (await VerifyAsync(id, attachment, medicalOfficerId)).Outcome);
        }

        // The Optional previous record is still pending; it doesn't block.
        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(id)).Outcome);
        Assert.Equal(4L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestDocumentReviews" WHERE "MedicalRequestId" = {id} AND "Action" = 'Verified' AND "ActedBy" = {medicalOfficerId}"""));
    }

    // ---- Reject and replace (D5) ----

    [DatabaseFact]
    public async Task ARejectedDocument_IsReplaced_TheOldOneIsSuperseded_AndStillReadable()
    {
        var id = await SubmittedRequestAsync(4);
        var passport = await AttachmentAsync(id, StandardDocumentTypes.ValidIdPassportCode);
        var rejectKey = NewKey();

        await using (var scope = Demo(medicalOfficerId))
        {
            var rejected = await Reviews(scope.ServiceProvider, Permissions.MedicalRequestsVerifyDocuments).RejectAsync(
                id, passport, new RejectDocumentInput(await AttachmentVersionAsync(passport), "illegible", null), rejectKey, CancellationToken.None);
            Assert.Equal("Rejected", rejected.Done!.State);
        }

        var refused = await ApproveAsync(id);
        Assert.Contains(new UnverifiedRequirement("Valid ID / Passport", UnverifiedStates.Rejected), refused.Missing!);

        var replaceKey = NewKey();
        ReviewResult replaced;
        await using (var scope = Demo())
        {
            var reviews = Reviews(scope.ServiceProvider, Permissions.MedicalRequestsUploadDocuments);
            var version = (await AttachmentVersionAsync(passport)).ToString();
            replaced = await reviews.ReplaceAsync(
                id, passport, new ReplaceDocumentInput(new MemoryStream(Pdf($"new-{Guid.NewGuid():N}")), "passport.pdf", version), replaceKey, CancellationToken.None);
            Assert.Equal((ReviewOutcome.Done, "PendingReview"), (replaced.Outcome, replaced.Done!.State));

            // The same key again answers the same; the rejection's key can't replace; the old one can't be replaced twice.
            var replay = await reviews.ReplaceAsync(
                id, passport, new ReplaceDocumentInput(new MemoryStream(Pdf($"again-{Guid.NewGuid():N}")), "passport.pdf", version), replaceKey, CancellationToken.None);
            Assert.Equal((ReviewOutcome.Replayed, replaced.Done.Id), (replay.Outcome, replay.Done!.Id));
            var reused = await reviews.ReplaceAsync(
                id, passport, new ReplaceDocumentInput(new MemoryStream(Pdf($"reuse-{Guid.NewGuid():N}")), "passport.pdf", version), rejectKey, CancellationToken.None);
            Assert.Equal(ReviewOutcome.KeyReused, reused.Outcome);
            var twice = await reviews.ReplaceAsync(
                id, passport, new ReplaceDocumentInput(new MemoryStream(Pdf($"twice-{Guid.NewGuid():N}")), "passport.pdf", version), NewKey(), CancellationToken.None);
            Assert.Equal(ReviewCodes.Superseded, twice.Code);
        }

        await using (var scope = Demo())
        {
            var store = scope.ServiceProvider.GetRequiredService<IRequestDetailStore>();
            var current = await store.IncludedAttachmentsAsync(id, CancellationToken.None);
            Assert.DoesNotContain(current, d => d.Id == passport);
            Assert.Contains(current, d => d.Id == replaced.Done.Id);
            Assert.NotNull(await store.IncludedAttachmentAsync(id, passport, CancellationToken.None));

            var documents = await scope.ServiceProvider.GetRequiredService<IDocumentsTabStore>().DocumentsAsync(id, CancellationToken.None);
            var old = documents.Single(d => d.Id == passport);
            Assert.Equal((DocumentVerificationStatus.Rejected, "Illegible"), (old.Verification!.Value, old.RejectionReason));
            Assert.Equal(passport, documents.Single(d => d.Id == replaced.Done.Id).ReplacesAttachmentId);
        }

        Assert.Equal("Rejected,Replaced", await database.ScalarAsync<string>(
            $"""SELECT string_agg("Action", ',' ORDER BY "Id") FROM "MedicalRequestDocumentReviews" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestDocumentReviews" SET "Code" = 'expired' WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestDocumentReviews" WHERE "MedicalRequestId" = {id}"""));

        // A replacement can't point at another request's document, nor can two documents replace the same one.
        Assert.Equal("23503", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestAttachments" SET "ReplacesAttachmentId" = {passport} WHERE "MedicalRequestId" <> {id} AND "Id" = (SELECT min("Id") FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" <> {id})"""));
        Assert.Equal("23505", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestAttachments" SET "ReplacesAttachmentId" = {passport} WHERE "Id" = {await AttachmentAsync(id, StandardDocumentTypes.CrewInformationSheetCode)}"""));
    }

    // ---- Applicability (D1) and the requirement upload (D3) ----

    [DatabaseFact]
    public async Task AReviewer_DecidesAConditionalRequirement_AndAMissingOneIsUploaded_ForReview()
    {
        var id = await SubmittedRequestAsync(5);
        var vaccination = await database.ScalarAsync<int>($"""
            SELECT q."Id" FROM "MedicalRequestDocumentRequirements" q JOIN "DocumentTypes" t ON t."Id" = q."DocumentTypeId"
            WHERE q."MedicalRequestId" = {id} AND t."Code" = 'VACCINATION_RECORD'
            """);
        var version = (uint)await database.ScalarAsync<long>($"""SELECT "xmin"::text::bigint FROM "MedicalRequestDocumentRequirements" WHERE "Id" = {vaccination}""");

        await using (var scope = Demo(medicalOfficerId))
        {
            var set = await Reviews(scope.ServiceProvider, Permissions.MedicalRequestsVerifyDocuments).SetApplicabilityAsync(
                id, vaccination, new SetApplicabilityInput(version, true, "Flagged in Panama."), NewKey(), CancellationToken.None);
            Assert.Equal("Applies", set.Done!.State);
        }

        foreach (var attachment in await RequiredAttachmentsAsync(id))
        {
            await VerifyAsync(id, attachment, medicalOfficerId);
        }

        Assert.Equal([new UnverifiedRequirement("Vaccination Record", UnverifiedStates.Missing)], (await ApproveAsync(id)).Missing);

        await using (var scope = Demo())
        {
            var reviews = Reviews(scope.ServiceProvider, Permissions.MedicalRequestsUploadDocuments);
            var notRequired = await reviews.UploadRequirementAsync(
                id, new StageDocumentUploadInput(new MemoryStream(Pdf($"other-{Guid.NewGuid():N}")), "other.pdf",
                    (await TypeIdAsync(StandardDocumentTypes.OtherCode)).ToString()), CancellationToken.None);
            Assert.Equal(ReviewCodes.NotRequirement, notRequired.Code);

            var uploaded = await reviews.UploadRequirementAsync(
                id, new StageDocumentUploadInput(new MemoryStream(Pdf($"vax-{Guid.NewGuid():N}")), "vaccination.pdf",
                    (await TypeIdAsync(StandardDocumentTypes.VaccinationRecordCode)).ToString()), CancellationToken.None);
            Assert.Equal((ReviewOutcome.Done, "PendingReview"), (uploaded.Outcome, uploaded.Done!.State));
            Assert.Equal("request-creation", await database.ScalarAsync<string>(
                $"""SELECT "Stage" FROM "MedicalRequestAttachments" WHERE "Id" = {uploaded.Done.Id}"""));
        }

        await VerifyAsync(id, await AttachmentAsync(id, StandardDocumentTypes.VaccinationRecordCode), medicalOfficerId);
        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(id)).Outcome);
    }

    // ---- The data migration (section 3.8) ----

    [DatabaseFact]
    public async Task TheBackfill_GivesEachSubmittedRequestASnapshot_AndVerifiesOnlyApprovedRequestsDocuments_AndRunsTwice()
    {
        var pending = await SubmittedRequestAsync(6);
        var approved = await SubmittedRequestAsync(7);
        foreach (var attachment in await RequiredAttachmentsAsync(approved))
        {
            await VerifyAsync(approved, attachment, medicalOfficerId);
        }

        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(approved)).Outcome);

        // As before document verification: no snapshot, no review.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            DELETE FROM "MedicalRequestDocumentRequirements" WHERE "MedicalRequestId" IN ({pending}, {approved})
              AND NOT EXISTS (SELECT 1 FROM "MedicalRequestDocumentReviews" r WHERE r."RequirementId" = "MedicalRequestDocumentRequirements"."Id");
            UPDATE "MedicalRequestAttachments" SET "VerificationStatus" = NULL, "ReviewedAt" = NULL, "ReviewedBy" = NULL
            WHERE "MedicalRequestId" IN ({pending}, {approved});
            """));

        for (var run = 0; run < 2; run++)
        {
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, DocumentVerificationData.BackfillRequirementsSql));
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, DocumentVerificationData.BackfillVerificationSql));
        }

        Assert.Equal(6L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestDocumentRequirements" WHERE "MedicalRequestId" = {pending} AND "Backfilled" """));
        Assert.Equal("PendingReview:False", await database.ScalarAsync<string>($"""
            SELECT string_agg(DISTINCT "VerificationStatus" || ':' || CASE WHEN "VerificationBackfilled" THEN 'True' ELSE 'False' END, ',')
            FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {pending}
            """));
        Assert.Equal("Verified:True", await database.ScalarAsync<string>($"""
            SELECT string_agg(DISTINCT "VerificationStatus" || ':' || CASE WHEN "VerificationBackfilled" THEN 'True' ELSE 'False' END, ',')
            FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {approved}
            """));
    }

    [DatabaseFact]
    public async Task EveryClient_HasTheRejectionReasons()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal("illegible,expired,wrong-document,incomplete,other", await database.ScalarAsync<string>(
                $"""SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "DocumentRejectionReasons" WHERE "ClientId" = {client} AND "IsActive" """));
        }
    }

    [DatabaseFact]
    public void TheMigrationsCondition_IsTheCodes()
    {
        Assert.Equal(DocumentVerificationData.PanamaFlagCondition, StandardDocumentTypes.PanamaFlagCondition);
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
