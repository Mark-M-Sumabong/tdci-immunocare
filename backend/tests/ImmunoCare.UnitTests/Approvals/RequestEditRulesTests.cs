using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>Edit after submission (medical-request-actions.md, Part 2, decisions 5 and 6): the matrix, the payload, the rules and the preview.</summary>
public sealed class RequestEditRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(8));
    private static readonly WorkingCalendar Manila = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);

    private static readonly EditReferences Available = new("Crewing", true, "MV Aurora", new DateOnly(2027, 2, 1), true);

    private static EditableRequest Request(
        MedicalRequestStage stage = MedicalRequestStage.Approved, CoverageType? coverage = CoverageType.CompanyCovered, int? share = null, DateOnly? appointment = null) =>
        new(
            100, stage, 7, MedicalRequestPriority.Standard, 4, 11, "Night shift only", coverage, share,
            new NamedReference(458, "Dela Cruz, Juan"), MedicalRequestKind.MedicalService, new NamedReference(1, "PEME"),
            new NamedReference(3, "Seafarer PEME"), new NamedReference(5, "HealthFirst"), appointment ?? new DateOnly(2027, 1, 12), new TimeOnly(9, 0),
            new DateOnly(2027, 1, 20), Now.AddDays(-4), stage == MedicalRequestStage.PendingApproval ? null : Now.AddDays(-3), 5,
            new CoverageDefault(CoverageType.CompanyCovered, null, CoveragePolicySource.Client));

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static EditChange Change(string json)
    {
        var errors = new FieldErrors();
        var change = EditChange.Parse(Json(json), errors);
        Assert.True(errors.IsEmpty);
        return change!;
    }

    private static EditEvaluation Evaluate(string json, EditableRequest? request = null, EditReferences? references = null) =>
        EditRules.Evaluate(request ?? Request(), Change(json), references ?? Available);

    // Decision 5's table, every cell.

    public static TheoryData<string, string, string, string, string> Matrix => new()
    {
        // field, Pending Approval, Approved, Scheduled, In Progress and later
        { "priority", "Minor", "Minor", "Minor", "Status" },
        { "requestingUnitId", "Minor", "Minor", "Minor", "Status" },
        { "deploymentId", "Minor", "Minor", "Minor", "Status" },
        { "remarks", "Minor", "Minor", "Minor", "Status" },
        { "coverageType", "Minor", "Material", "Material", "Status" },
        { "companySharePercent", "Minor", "Material", "Material", "Status" },
        { "crewMemberId", "NewRequest", "NewRequest", "NewRequest", "NewRequest" },
        { "requestType", "NewRequest", "NewRequest", "NewRequest", "NewRequest" },
        { "purposeId", "NewRequest", "NewRequest", "NewRequest", "NewRequest" },
        { "serviceTypeIds", "NewRequest", "NewRequest", "NewRequest", "NewRequest" },
        { "packageId", "NewRequest", "NewRequest", "NewRequest", "NewRequest" },
        { "targetCompletionDate", "Calculated", "Calculated", "Calculated", "Calculated" },
        { "clinicId", "Reschedule", "Reschedule", "Reschedule", "Reschedule" },
        { "appointmentDate", "Reschedule", "Reschedule", "Reschedule", "Reschedule" },
        { "appointmentStartTime", "Reschedule", "Reschedule", "Reschedule", "Reschedule" },
        { "documents", "Documents", "Documents", "Documents", "Documents" },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void EveryCellOfTheMatrix(string field, string pending, string approved, string scheduled, string later)
    {
        string Cell(MedicalRequestStage stage)
        {
            var cell = EditMatrix.Of(field, stage);
            Assert.Equal(cell.Rule == EditRule.Locked, cell.Lock is not null);
            return cell.Lock?.ToString() ?? cell.Rule.ToString();
        }

        Assert.Equal(pending, Cell(MedicalRequestStage.PendingApproval));
        Assert.Equal(approved, Cell(MedicalRequestStage.Approved));
        Assert.Equal(scheduled, Cell(MedicalRequestStage.Scheduled));
        foreach (var stage in new[]
                 {
                     MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, MedicalRequestStage.Completed,
                     MedicalRequestStage.Rejected, MedicalRequestStage.Cancelled, MedicalRequestStage.Draft,
                 })
        {
            Assert.Equal(later, Cell(stage));
        }
    }

    [Fact]
    public void TheMatrixTest_CoversEveryField() =>
        Assert.Equal(EditFields.All.Order(StringComparer.Ordinal), Matrix.Select(row => (string)row[0]).Order(StringComparer.Ordinal));

    // The payload.

    [Theory]
    [InlineData("[]")]
    [InlineData("\"priority\"")]
    [InlineData("null")]
    [InlineData("""{"stage":"Completed"}""")]
    public void APayload_ThatIsntAnObjectOfKnownFields_IsRefused(string json)
    {
        var errors = new FieldErrors();
        Assert.Null(EditChange.Parse(Json(json), errors));
        Assert.True(errors.Has("payload"));
    }

    [Theory]
    [InlineData("""{"priority":"Whenever"}""", "priority")]
    [InlineData("""{"priority":2}""", "priority")]
    [InlineData("""{"priority":null}""", "priority")]
    [InlineData("""{"requestingUnitId":0}""", "requestingUnitId")]
    [InlineData("""{"requestingUnitId":null}""", "requestingUnitId")]
    [InlineData("""{"deploymentId":"11"}""", "deploymentId")]
    [InlineData("""{"remarks":5}""", "remarks")]
    [InlineData("""{"coverageType":"Free"}""", "coverageType")]
    [InlineData("""{"companySharePercent":100}""", "companySharePercent")]
    [InlineData("""{"companySharePercent":50.5}""", "companySharePercent")]
    public void AnUnreadableValue_IsAProblemOfItsField_AndChangesNothing(string json, string field)
    {
        var edit = Evaluate(json);
        Assert.Equal([field], edit.Problems.Keys);
        Assert.Empty(edit.Changed);
    }

    [Fact]
    public void RemarksTooLong_AreRefused()
    {
        var edit = Evaluate(JsonSerializer.Serialize(new { remarks = new string('x', MedicalRequest.RemarksMaxLength + 1) }));
        Assert.Equal(["remarks"], edit.Problems.Keys);
    }

    [Fact]
    public void TheStoredForm_HoldsOnlyWhatChanges_AndReadsBackTheSame()
    {
        var edit = Evaluate("""{"priority":"Urgent","requestingUnitId":4,"deploymentId":null,"remarks":"  "}""");

        Assert.Equal("""{"priority":"Urgent","deploymentId":null,"remarks":null}""", edit.ToStore().ToJson());
        var again = EditRules.Evaluate(Request(), Change(edit.ToStore().ToJson()), Available);
        Assert.Equal(edit.Changed, again.Changed);
        Assert.Equal(edit.ToStore().ToJson(), again.ToStore().ToJson());
    }

    // The rules.

    [Theory]
    [InlineData("""{"clinicId":9}""", "clinicId")]
    [InlineData("""{"appointmentDate":"2027-01-15"}""", "appointmentDate")]
    [InlineData("""{"appointmentStartTime":"10:00"}""", "appointmentStartTime")]
    [InlineData("""{"targetCompletionDate":"2027-01-30"}""", "targetCompletionDate")]
    [InlineData("""{"purposeId":2}""", "purposeId")]
    [InlineData("""{"documents":[]}""", "documents")]
    public void ALockedField_IsRefused_WhateverItsValue(string json, string field)
    {
        foreach (var stage in new[] { MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, MedicalRequestStage.Scheduled })
        {
            var edit = Evaluate(json, Request(stage));
            Assert.Equal(EditMessages.Of(EditMatrix.Of(field, stage).Lock!.Value), edit.Problems[field]);
            Assert.Empty(edit.Changed);
        }
    }

    [Fact]
    public void AMixedEdit_IsMaterialAsAWhole_AndMinorBeforeApproval()
    {
        const string json = """{"priority":"Urgent","coverageType":"SelfPay"}""";

        Assert.True(Evaluate(json).Material);
        Assert.Equal(["priority", "coverageType"], Evaluate(json).Changed);
        Assert.False(Evaluate(json, Request(MedicalRequestStage.PendingApproval)).Material);
        Assert.False(Evaluate("""{"priority":"Urgent"}""").Material);
    }

    [Fact]
    public void TheSameValues_ChangeNothing()
    {
        var edit = Evaluate("""{"priority":"Standard","requestingUnitId":4,"deploymentId":11,"remarks":" Night shift only ","coverageType":"CompanyCovered"}""");
        Assert.Empty(edit.Changed);
        Assert.Empty(edit.Problems);
        Assert.False(edit.Material);
    }

    [Fact]
    public void Coverage_NeedsAShareWhenPartial_AndDropsItOtherwise()
    {
        Assert.Equal(ServiceCoverageValidator.EnterCompanyShare, Evaluate("""{"coverageType":"PartiallyCovered"}""").Problems["companySharePercent"]);

        var partial = Evaluate("""{"coverageType":"PartiallyCovered","companySharePercent":60}""");
        Assert.Equal((CoverageType.PartiallyCovered, 60, true), (partial.After.CoverageType, partial.After.CompanySharePercent, partial.OverriddenFromPolicy));

        var back = Evaluate("""{"coverageType":"CompanyCovered"}""", Request(coverage: CoverageType.PartiallyCovered, share: 60));
        Assert.Equal(["coverageType", "companySharePercent"], back.Changed);
        Assert.Equal((CoverageType.CompanyCovered, (int?)null, false), (back.After.CoverageType, back.After.CompanySharePercent, back.OverriddenFromPolicy));

        var shareOnly = Evaluate("""{"companySharePercent":70}""", Request(coverage: CoverageType.PartiallyCovered, share: 60));
        Assert.Equal(["companySharePercent"], shareOnly.Changed);
        Assert.True(shareOnly.Material);
    }

    [Fact]
    public void ANewUnitOrVessel_MustBeAvailable_ButAnOldOneDoesntBlockOtherFields()
    {
        var none = new EditReferences();
        Assert.Equal(MedicalRequestDraftValidator.RequestingUnitUnavailable, Evaluate("""{"requestingUnitId":8}""", references: none).Problems["requestingUnitId"]);
        Assert.Equal(MedicalRequestDraftValidator.DeploymentMismatch, Evaluate("""{"deploymentId":12}""", references: none).Problems["deploymentId"]);
        Assert.Empty(Evaluate("""{"priority":"Urgent","requestingUnitId":4,"deploymentId":11}""", references: none).Problems);
        Assert.Empty(Evaluate("""{"deploymentId":null}""", references: none).Problems);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Scheduled, 2, true)]
    [InlineData(MedicalRequestStage.Scheduled, 1, false)]
    [InlineData(MedicalRequestStage.Approved, 2, false)]
    public void AVessel_JoinedBeforeTheAppointment_IsRefusedOnlyWhenScheduled(MedicalRequestStage stage, int dayOfAppointment, bool refused)
    {
        var edit = Evaluate("""{"deploymentId":12}""", Request(stage, appointment: new DateOnly(2027, 2, dayOfAppointment)));
        Assert.Equal(refused ? EditMessages.AppointmentAfterJoining : null, edit.Problems.GetValueOrDefault("deploymentId"));
    }

    // The preview.

    private static EditPreviewView Preview(EditableRequest request, string json, MedicalRequestCostEstimate? estimate = null) =>
        EditPreviewBuilder.Build(request, EditRules.Evaluate(request, Change(json), Available), Available, Available, estimate, Manila, Now, changePending: false);

    [Fact]
    public void TargetCompletion_IsTheServersOwn_WhateverIsSent()
    {
        var pending = Preview(Request(MedicalRequestStage.PendingApproval), "{}").TargetCompletion;
        Assert.Equal((new DateOnly(2027, 1, 20), "requested"), (pending.Date, pending.Basis));

        // Approved on 25 December (a Friday, no holidays here): five working days later is 1 January.
        var approved = Preview(Request(), """{"targetCompletionDate":"2030-01-01","priority":"Critical"}""");
        Assert.Equal((new DateOnly(2027, 1, 1), "sla"), (approved.TargetCompletion.Date, approved.TargetCompletion.Basis));
        Assert.NotNull(approved.Fields.Single(f => f.Field == "targetCompletionDate").Problem);
    }

    [Fact]
    public void ThePreview_ListsEveryField_WithItsRule_ValuesAndNames()
    {
        var preview = Preview(Request(), """{"priority":"Urgent","coverageType":"SelfPay","clinicId":9}""");

        Assert.Equal(EditFields.All, preview.Fields.Select(f => f.Field));
        Assert.True(preview.HasChanges && preview.NeedsApproval);
        var priority = preview.Fields.Single(f => f.Field == "priority");
        Assert.Equal((EditRule.Minor, "Standard", "Urgent"), (priority.Rule, priority.Before.Value, priority.After!.Value));
        var unit = preview.Fields.Single(f => f.Field == "requestingUnitId");
        Assert.Equal(("4", "Crewing", null), (unit.Before.Value, unit.Before.Label, unit.After));
        var clinic = preview.Fields.Single(f => f.Field == "clinicId");
        Assert.Equal((EditRule.Locked, EditLock.Reschedule, "HealthFirst", null), (clinic.Rule, clinic.Lock, clinic.Before.Label, clinic.After));
        Assert.NotNull(clinic.Problem);
        Assert.Equal((CoverageType.SelfPay, true), (preview.Coverage.After.CoverageType, preview.Coverage.After.DiffersFromPolicy));
        Assert.Null(preview.Estimate);
    }

    private static MedicalRequestCostEstimate Estimate(DateTimeOffset? frozenAt) => new()
    {
        ClientId = 1, MedicalRequestId = 100, Sequence = 2, Reason = CostEstimateReason.Approved, IsCurrent = true, FrozenAt = frozenAt,
        PricedOn = new DateOnly(2026, 12, 25), CoverageType = CoverageType.CompanyCovered, LimitPerRequest = 1000m, UnpricedCount = 1,
        Total = 1500.01m, CompanyTotal = 1000m, CrewTotal = 500.01m,
        Items =
        [
            new() { Position = 2, ItemCode = "XRAY", ItemName = "Chest X-ray", Price = 500m, CompanyAmount = 0m, CrewAmount = 500m, PriceListItemId = 8, PriceListVersion = 1 },
            new() { Position = 1, ItemCode = "LAB", ItemName = "Laboratory", Price = 1000.01m, CompanyAmount = 1000m, CrewAmount = 0.01m, PriceListItemId = 7, PriceListVersion = 3 },
        ],
    };

    [Fact]
    public void ThePreviewsSplit_IsTheOneThatIsStored()
    {
        var current = Estimate(Now.AddDays(-3));
        var preview = Preview(Request(), """{"coverageType":"PartiallyCovered","companySharePercent":50}""", current).Estimate!;

        Assert.Equal(("1500.01", true), (preview.Total.Amount, preview.Incomplete));
        Assert.Equal(("1000.00", CoverageStatus.ExceedsLimit), (preview.Before.Company.Amount, preview.Before.Status));
        Assert.Equal(CoverageStatus.PartiallyCovered, preview.After.Status);

        var stored = CostEstimateSnapshots.OnCoverageChanged(current, CoverageType.PartiallyCovered, 50, true, Now, 20)!;
        Assert.Equal(preview.After.Company.Amount, MoneyRules.Text(stored.CompanyTotal));
        Assert.Equal(preview.After.Crew.Amount, MoneyRules.Text(stored.CrewTotal));
        Assert.Equal((1500.01m, stored.Total), (stored.CompanyTotal + stored.CrewTotal, 1500.01m));
        Assert.Equal((CostEstimateReason.CoverageChanged, 3, Now, 20), (stored.Reason, stored.Sequence, stored.FrozenAt, stored.TakenBy));
        Assert.Equal(["LAB", "XRAY"], stored.Items.OrderBy(i => i.Position).Select(i => i.ItemCode));
        Assert.Equal((current.PricedOn, 1000m, 1), (stored.PricedOn, stored.LimitPerRequest, stored.UnpricedCount));
        Assert.True(stored.IsCurrent && !current.IsCurrent);
    }

    [Fact]
    public void AnEstimateNotFrozenYet_StaysUnfrozen_AndNoEstimateStaysNone()
    {
        Assert.Null(CostEstimateSnapshots.OnCoverageChanged(Estimate(null), CoverageType.SelfPay, null, true, Now, 10)!.FrozenAt);
        Assert.Null(CostEstimateSnapshots.OnCoverageChanged(null, CoverageType.SelfPay, null, true, Now, 10));
    }

    // Who may.

    [Fact]
    public void BeforeApproval_OnlyTheCreatorWithCreate_AndAfterIt_TheEditPermission()
    {
        ChangeRequestTarget Target(MedicalRequestStage stage) => new(100, 1, stage, 7, 10);

        Assert.Equal(new ChangeRequestAccess("medical-requests.create", CreatorOnly: true), EditAccess.For(Target(MedicalRequestStage.PendingApproval)));
        foreach (var stage in new[] { MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, MedicalRequestStage.Completed })
        {
            Assert.Equal(new ChangeRequestAccess("medical-requests.edit"), EditAccess.For(Target(stage)));
        }
    }
}
