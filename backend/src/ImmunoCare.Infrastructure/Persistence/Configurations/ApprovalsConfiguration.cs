using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Request actions' tables (medical-request-actions.md, Part 2, decisions 1 and 3). Every reference includes ClientId, so
// the database refuses a link to another client's row. Decisions are append-only (a trigger in the migration).

internal static class ApprovalReferences
{
    public static void ReferencesChangeRequest<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndChangeRequestId)
        where T : class =>
        builder.HasOne<ChangeRequest>().WithMany()
            .HasForeignKey(clientAndChangeRequestId)
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

    /// <summary>The steps an instance copied at submission, stored as JSON with enums by name.</summary>
    public static readonly JsonSerializerOptions StepJson = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
}

internal sealed class ApprovalPolicyConfiguration : IEntityTypeConfiguration<ApprovalPolicy>
{
    public void Configure(EntityTypeBuilder<ApprovalPolicy> builder)
    {
        builder.HasAlternateKey(p => new { p.ClientId, p.Id });
        builder.HasIndex(p => new { p.ClientId, p.ActionType, p.Order });
        builder.Property(p => p.Name).HasMaxLength(ApprovalPolicy.NameMaxLength);
        builder.Property(p => p.ConditionCode).HasMaxLength(ApprovalPolicy.ConditionMaxLength);
        builder.Property(p => p.IsActive).HasDefaultValue(true);
        builder.HasMany(p => p.Steps).WithOne()
            .HasForeignKey(s => new { s.ClientId, s.PolicyId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint("CK_ApprovalPolicies_Name", "length(btrim(\"Name\")) > 0"));
    }
}

internal sealed class ApprovalPolicyStepConfiguration : IEntityTypeConfiguration<ApprovalPolicyStep>
{
    public void Configure(EntityTypeBuilder<ApprovalPolicyStep> builder)
    {
        builder.HasIndex(s => new { s.ClientId, s.PolicyId, s.Level }).IsUnique();
        builder.Property(s => s.ApproverRoleCode).HasMaxLength(ApprovalPolicyStep.RoleCodeMaxLength);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ApprovalPolicySteps_Level", "\"Level\" > 0");
            t.HasCheckConstraint("CK_ApprovalPolicySteps_Due", "\"DueWorkingHours\" > 0");
            t.HasCheckConstraint(
                "CK_ApprovalPolicySteps_Approver",
                "(\"ApproverKind\" = 'Role') = (\"ApproverRoleCode\" IS NOT NULL) AND (\"ApproverKind\" = 'User') = (\"ApproverUserId\" IS NOT NULL)");
        });
    }
}

internal sealed class ApprovalInstanceConfiguration : IEntityTypeConfiguration<ApprovalInstance>
{
    public void Configure(EntityTypeBuilder<ApprovalInstance> builder)
    {
        builder.HasAlternateKey(i => new { i.ClientId, i.Id });
        builder.ReferencesRequest(i => new { i.ClientId, i.MedicalRequestId });
        builder.ReferencesChangeRequest(i => new { i.ClientId, i.ChangeRequestId });
        builder.HasOne<RecordUpdate>().WithMany()
            .HasForeignKey(i => new { i.ClientId, i.RecordUpdateId })
            .HasPrincipalKey(u => new { u.ClientId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesClearance(i => new { i.ClientId, i.DeploymentClearanceId });
        builder.HasOne<ApprovalPolicy>().WithMany()
            .HasForeignKey(i => new { i.ClientId, i.PolicyId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // One approval per change request, record update or clearance; the queue reads the pending ones.
        builder.HasIndex(i => new { i.ClientId, i.ChangeRequestId }).IsUnique();
        builder.HasIndex(i => new { i.ClientId, i.RecordUpdateId }).IsUnique();
        builder.HasIndex(i => new { i.ClientId, i.DeploymentClearanceId }).IsUnique();
        builder.HasIndex(i => new { i.ClientId, i.Status });
        builder.HasIndex(i => new { i.ClientId, i.MedicalRequestId });

        // "Approvals that name this person": array overlap and containment use GIN.
        builder.HasIndex(i => i.ApproverRoleCodes).HasMethod("gin");
        builder.HasIndex(i => i.ApproverUserIds).HasMethod("gin");

        builder.Property(i => i.Steps)
            .HasColumnType("jsonb")
            .HasConversion(
                steps => JsonSerializer.Serialize(steps, ApprovalReferences.StepJson),
                json => JsonSerializer.Deserialize<List<ApprovalStepSpec>>(json, ApprovalReferences.StepJson) ?? new List<ApprovalStepSpec>(),
                new ValueComparer<List<ApprovalStepSpec>>(
                    (a, b) => a!.SequenceEqual(b!),
                    steps => steps.Aggregate(0, (hash, step) => HashCode.Combine(hash, step.GetHashCode())),
                    steps => steps.ToList()));
        builder.Property(i => i.Version).IsRowVersion();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ApprovalInstances_Level", "\"CurrentLevel\" > 0");
            t.HasCheckConstraint("CK_ApprovalInstances_Finished", "(\"Status\" = 'Pending') = (\"FinishedAt\" IS NULL)");
            t.HasCheckConstraint(
                "CK_ApprovalInstances_Subject",
                "(\"ChangeRequestId\" IS NULL) = (\"MedicalRequestId\" IS NULL) AND num_nonnulls(\"ChangeRequestId\", \"RecordUpdateId\", \"DeploymentClearanceId\") = 1");
        });
    }
}

internal sealed class ApprovalStepDecisionConfiguration : IEntityTypeConfiguration<ApprovalStepDecision>
{
    public void Configure(EntityTypeBuilder<ApprovalStepDecision> builder)
    {
        builder.HasOne<ApprovalInstance>().WithMany()
            .HasForeignKey(d => new { d.ClientId, d.InstanceId })
            .HasPrincipalKey(i => new { i.ClientId, i.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesUser(d => new { d.ClientId, d.DecidedBy });
        builder.HasIndex(d => new { d.ClientId, d.InstanceId, d.Level });
        builder.HasIndex(d => new { d.ClientId, d.DecidedBy, d.DecidedAt });
        builder.HasIdempotencyKey(d => new { d.ClientId, d.IdempotencyKey }, "ApprovalStepDecisions");

        builder.Property(d => d.ReasonCode).HasMaxLength(ApprovalStepDecision.ReasonCodeMaxLength);
        builder.Property(d => d.Note).HasMaxLength(ApprovalStepDecision.NoteMaxLength);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ApprovalStepDecisions_Reason", "(\"Decision\" = 'Rejected') = (\"ReasonCode\" IS NOT NULL)");
            t.HasCheckConstraint("CK_ApprovalStepDecisions_Source", "\"Source\" IS NULL OR \"Decision\" = 'Acknowledged'");
            t.HasCheckConstraint("CK_ApprovalStepDecisions_Contact", "\"ContactId\" IS NULL OR \"Source\" IS NOT NULL");
        });
    }
}

internal sealed class ChangeRequestConfiguration : IEntityTypeConfiguration<ChangeRequest>
{
    public void Configure(EntityTypeBuilder<ChangeRequest> builder)
    {
        builder.HasAlternateKey(c => new { c.ClientId, c.Id });
        builder.ReferencesRequest(c => new { c.ClientId, c.MedicalRequestId });
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.Status });
        builder.HasIdempotencyKey(c => new { c.ClientId, c.IdempotencyKey }, "ChangeRequests");
        builder.HasIndex(c => new { c.ClientId, c.SubmitIdempotencyKey }).IsUnique()
            .HasFilter("\"SubmitIdempotencyKey\" IS NOT NULL")
            .HasDatabaseName("IX_ChangeRequests_SubmitIdempotencyKey");

        // Decision 3: one Edit, Reschedule or Cancellation pending per request; one open escalation; one pending Reopen;
        // and one draft per person, kind and request. Two submits racing can't both pass.
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId }, ChangeRequestIndexes.OneChangePending).IsUnique()
            .HasFilter("\"Status\" = 'PendingApproval' AND \"Kind\" IN ('Edit', 'Reschedule', 'Cancellation')");
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId }, ChangeRequestIndexes.OneEscalationOpen).IsUnique()
            .HasFilter("\"Status\" IN ('Open', 'InReview') AND \"Kind\" = 'Escalation'");
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId }, ChangeRequestIndexes.OneReopenPending).IsUnique()
            .HasFilter("\"Status\" = 'PendingApproval' AND \"Kind\" = 'Reopen'");
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.Kind, c.CreatedBy }, ChangeRequestIndexes.OneDraft).IsUnique()
            .HasFilter("\"Status\" = 'Draft'");

        builder.Property(c => c.Payload).HasColumnType("jsonb");
        builder.Property(c => c.Before).HasColumnType("jsonb");
        builder.Property(c => c.ReasonCode).HasMaxLength(ChangeRequest.ReasonCodeMaxLength);
        builder.Property(c => c.ReasonText).HasMaxLength(ChangeRequest.ReasonTextMaxLength);
        builder.Property(c => c.ParentStepKey).HasMaxLength(ChangeRequest.StepKeyMaxLength);
        builder.Property(c => c.Version).IsRowVersion();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ChangeRequests_PayloadVersion", "\"PayloadVersion\" > 0");
            t.HasCheckConstraint("CK_ChangeRequests_Submitted", "(\"SubmittedAt\" IS NULL) = (\"SubmittedBy\" IS NULL)");
            t.HasCheckConstraint("CK_ChangeRequests_Finished", "(\"FinishedAt\" IS NULL) = (\"FinishedBy\" IS NULL)");
            // A draft has never been submitted; anything else has, except a draft withdrawn before it was.
            t.HasCheckConstraint(
                "CK_ChangeRequests_Draft",
                "CASE \"Status\" WHEN 'Draft' THEN \"SubmittedAt\" IS NULL WHEN 'Withdrawn' THEN TRUE ELSE \"SubmittedAt\" IS NOT NULL END");

            // Only an edit of minor fields is applied without an approval (decision 5).
            t.HasCheckConstraint(
                "CK_ChangeRequests_Approval",
                "\"Kind\" = 'Escalation' OR (\"Kind\" = 'Edit' AND \"Status\" = 'Applied') OR \"Status\" = 'Draft' OR \"Status\" = 'Withdrawn' OR \"ApprovalInstanceId\" IS NOT NULL");
        });
    }
}

/// <summary>The names of decision 3's unique indexes: a violation of one is a 409, not a 500.</summary>
internal static class ChangeRequestIndexes
{
    public const string OneChangePending = "IX_ChangeRequests_OneChangePending";
    public const string OneEscalationOpen = "IX_ChangeRequests_OneEscalationOpen";
    public const string OneReopenPending = "IX_ChangeRequests_OneReopenPending";
    public const string OneDraft = "IX_ChangeRequests_OneDraft";
}

internal sealed class EscalationLevelConfiguration : IEntityTypeConfiguration<EscalationLevel>
{
    public void Configure(EntityTypeBuilder<EscalationLevel> builder)
    {
        builder.HasIndex(l => new { l.ClientId, l.Level }).IsUnique();
        builder.Property(l => l.RecipientRoleCode).HasMaxLength(ApprovalPolicyStep.RoleCodeMaxLength);
        builder.Property(l => l.IsActive).HasDefaultValue(true);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_EscalationLevels_Level", "\"Level\" > 0");
            t.HasCheckConstraint("CK_EscalationLevels_Response", "\"ResponseWorkingHours\" > 0");
            t.HasCheckConstraint(
                "CK_EscalationLevels_Recipient",
                "\"RecipientKind\" IN ('Role', 'User') AND (\"RecipientKind\" = 'Role') = (\"RecipientRoleCode\" IS NOT NULL) AND (\"RecipientKind\" = 'User') = (\"RecipientUserId\" IS NOT NULL)");
        });
    }
}

internal sealed class EscalationEventConfiguration : IEntityTypeConfiguration<EscalationEvent>
{
    public void Configure(EntityTypeBuilder<EscalationEvent> builder)
    {
        builder.ReferencesChangeRequest(e => new { e.ClientId, e.ChangeRequestId });
        builder.ReferencesRequest(e => new { e.ClientId, e.MedicalRequestId });
        builder.ReferencesUser(e => new { e.ClientId, e.ActedBy });
        builder.HasIndex(e => new { e.ClientId, e.ChangeRequestId, e.ActedAt });

        // Who may open the request (X-7) looks for its escalations' recipients.
        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId });
        builder.HasIdempotencyKey(e => new { e.ClientId, e.IdempotencyKey }, "EscalationEvents");

        builder.Property(e => e.Text).HasMaxLength(EscalationEvent.TextMaxLength);
        builder.Property(e => e.RecipientRoleCode).HasMaxLength(ApprovalPolicyStep.RoleCodeMaxLength);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_EscalationEvents_Level", "\"Level\" > 0");

            // Opening and moving up name the recipients and the deadline; nothing else does.
            t.HasCheckConstraint(
                "CK_EscalationEvents_Assignment",
                "CASE WHEN \"Kind\" IN ('Opened', 'EscalatedFurther') THEN \"RecipientKind\" IS NOT NULL AND \"CcRoleCodes\" IS NOT NULL AND \"DueAt\" IS NOT NULL AND (\"RecipientRoleCode\" IS NULL) <> (\"RecipientUserId\" IS NULL) ELSE \"RecipientKind\" IS NULL AND \"RecipientRoleCode\" IS NULL AND \"RecipientUserId\" IS NULL AND \"CcRoleCodes\" IS NULL AND \"DueAt\" IS NULL END");
            t.HasCheckConstraint("CK_EscalationEvents_Text", "\"Kind\" NOT IN ('NoteAdded', 'Resolved') OR length(btrim(\"Text\")) > 0 AND \"Text\" IS NOT NULL");
        });
    }
}

internal sealed class ChangeReasonConfiguration : IEntityTypeConfiguration<ChangeReason>
{
    public void Configure(EntityTypeBuilder<ChangeReason> builder)
    {
        builder.HasIndex(r => new { r.ClientId, r.Set, r.Code }).IsUnique();
        builder.Property(r => r.Code).HasMaxLength(ChangeReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(ChangeReason.NameMaxLength);
        builder.Property(r => r.IsActive).HasDefaultValue(true);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ChangeReasons_Code", "\"Code\" ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
            t.HasCheckConstraint("CK_ChangeReasons_Name", "length(btrim(\"Name\")) > 0");
        });
    }
}

internal sealed class ChangeRequestAttachmentConfiguration : IEntityTypeConfiguration<ChangeRequestAttachment>
{
    public void Configure(EntityTypeBuilder<ChangeRequestAttachment> builder)
    {
        builder.ReferencesChangeRequest(a => new { a.ClientId, a.ChangeRequestId });

        // The request's own file only, and on one change request only.
        builder.HasOne<MedicalRequestAttachment>().WithMany()
            .HasForeignKey(a => new { a.ClientId, a.MedicalRequestId, a.AttachmentId })
            .HasPrincipalKey(a => new { a.ClientId, a.MedicalRequestId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesRequest(a => new { a.ClientId, a.MedicalRequestId });
        builder.HasIndex(a => new { a.ClientId, a.AttachmentId }).IsUnique();
        builder.HasIndex(a => new { a.ClientId, a.ChangeRequestId });
    }
}
