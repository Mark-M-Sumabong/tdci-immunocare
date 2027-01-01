using System.Reflection;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Clients;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Domain.Readiness;
using ImmunoCare.Domain.Users;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// EF Core context for transactional persistence. Entity configurations
/// (IEntityTypeConfiguration&lt;T&gt;) in this assembly are applied automatically.
/// Naming follows the shared standard: quoted PascalCase tables and columns, integer keys.
/// Every client-owned entity is filtered to <see cref="ICurrentClient"/> (none when unset).
/// The OpenIddict tables (OAuth applications, authorizations, tokens, scopes) are added by
/// <c>UseOpenIddict</c> and follow the library's own design, as does <c>DataProtectionKeys</c>
/// (the ASP.NET Core Data Protection key ring, shared by every instance: environments.md, G2).
/// </summary>
public sealed class ImmunoCareDbContext(DbContextOptions<ImmunoCareDbContext> options, ICurrentClient currentClient)
    : DbContext(options), IDataProtectionKeyContext
{
    /// <summary>The Data Protection key ring; written only by the Data Protection library, append-only for the runtime account.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Client> Clients => Set<Client>();

    public DbSet<ClientHoliday> ClientHolidays => Set<ClientHoliday>();

    public DbSet<CrewMember> CrewMembers => Set<CrewMember>();

    public DbSet<Clinic> Clinics => Set<Clinic>();

    public DbSet<ClinicAccreditation> ClinicAccreditations => Set<ClinicAccreditation>();

    public DbSet<ClinicServiceType> ClinicServiceTypes => Set<ClinicServiceType>();

    public DbSet<ClinicOperatingHours> ClinicOperatingHours => Set<ClinicOperatingHours>();

    public DbSet<ClinicClosure> ClinicClosures => Set<ClinicClosure>();

    // Clinic Management (clinic-management.md, section 7).
    public DbSet<ClinicContract> ClinicContracts => Set<ClinicContract>();

    /// <summary>Why and when a clinic was switched on or off, or accredited.</summary>
    public DbSet<ClinicStatusChange> ClinicStatusChanges => Set<ClinicStatusChange>();

    /// <summary>The Idempotency-Keys of what was added to a clinic.</summary>
    public DbSet<ClinicChangeKey> ClinicChangeKeys => Set<ClinicChangeKey>();

    public DbSet<MedicalRequest> MedicalRequests => Set<MedicalRequest>();

    public DbSet<MedicalRequestPurpose> MedicalRequestPurposes => Set<MedicalRequestPurpose>();

    public DbSet<RequestingUnit> RequestingUnits => Set<RequestingUnit>();

    /// <summary>Last request number per client and year (changed through SQL only; see RequestNumbers).</summary>
    public DbSet<RequestNumberCounter> RequestNumberCounters => Set<RequestNumberCounter>();

    public DbSet<MedicalServiceType> MedicalServiceTypes => Set<MedicalServiceType>();

    public DbSet<MedicalPackage> MedicalPackages => Set<MedicalPackage>();

    public DbSet<MedicalPackageServiceType> MedicalPackageServiceTypes => Set<MedicalPackageServiceType>();

    public DbSet<MedicalPackageInclusion> MedicalPackageInclusions => Set<MedicalPackageInclusion>();

    public DbSet<MedicalRequestService> MedicalRequestServices => Set<MedicalRequestService>();

    public DbSet<CoveragePolicy> CoveragePolicies => Set<CoveragePolicy>();

    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();

    public DbSet<PackageRequiredDocumentType> PackageRequiredDocumentTypes => Set<PackageRequiredDocumentType>();

    /// <summary>Step 4: what describes each uploaded file; the files themselves are in IFileStorage.</summary>
    public DbSet<MedicalRequestAttachment> MedicalRequestAttachments => Set<MedicalRequestAttachment>();

    /// <summary>Step 5: every status transition of a request (append-only).</summary>
    public DbSet<MedicalRequestStatusChange> MedicalRequestStatusHistory => Set<MedicalRequestStatusChange>();

    /// <summary>Step 5: events waiting for a dispatcher (section 14.7); not client-filtered.</summary>
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>A request's procedures, copied from its package when the clinic's schedule is confirmed.</summary>
    public DbSet<MedicalRequestProcedure> MedicalRequestProcedures => Set<MedicalRequestProcedure>();

    /// <summary>Every reschedule of a confirmed appointment.</summary>
    public DbSet<MedicalRequestScheduleChange> MedicalRequestScheduleChanges => Set<MedicalRequestScheduleChange>();

    public DbSet<RescheduleReason> RescheduleReasons => Set<RescheduleReason>();

    /// <summary>Every procedure status change at the examination (M4).</summary>
    public DbSet<MedicalRequestProcedureChange> MedicalRequestProcedureChanges => Set<MedicalRequestProcedureChange>();

    public DbSet<WaiveReason> WaiveReasons => Set<WaiveReason>();

    /// <summary>The result codes per procedure kind (R4).</summary>
    public DbSet<ResultCode> ResultCodes => Set<ResultCode>();

    /// <summary>How long a clearance may be valid, by purpose (R5).</summary>
    public DbSet<ClearanceValidityRule> ClearanceValidityRules => Set<ClearanceValidityRule>();

    public DbSet<ResultCorrectionReason> ResultCorrectionReasons => Set<ResultCorrectionReason>();

    /// <summary>Every recording and correction of a request's results (R7), append-only.</summary>
    public DbSet<MedicalRequestResultChange> MedicalRequestResultChanges => Set<MedicalRequestResultChange>();

    /// <summary>The final documents linked to a request's results (R12).</summary>
    public DbSet<MedicalRequestResultDocument> MedicalRequestResultDocuments => Set<MedicalRequestResultDocument>();

    /// <summary>Why a crew member who isn't cleared leaves the process (section 13, F9).</summary>
    public DbSet<DispositionReason> DispositionReasons => Set<DispositionReason>();

    /// <summary>Why a request was cancelled (medical-request-actions.md, C3).</summary>
    public DbSet<CancelReason> CancelReasons => Set<CancelReason>();

    /// <summary>Why a submitted document is rejected (document verification, D5).</summary>
    public DbSet<DocumentRejectionReason> DocumentRejectionReasons => Set<DocumentRejectionReason>();

    /// <summary>The request's document requirements as they stood at submission (D1).</summary>
    public DbSet<MedicalRequestDocumentRequirement> MedicalRequestDocumentRequirements => Set<MedicalRequestDocumentRequirement>();

    /// <summary>Verify, reject, replace and applicability actions: append-only (D3 to D5).</summary>
    public DbSet<MedicalRequestDocumentReview> MedicalRequestDocumentReviews => Set<MedicalRequestDocumentReview>();

    /// <summary>A client's process per purpose (null: its default), versioned (process tracking, D1).</summary>
    public DbSet<ProcessDefinition> ProcessDefinitions => Set<ProcessDefinition>();

    public DbSet<ProcessDefinitionStep> ProcessDefinitionSteps => Set<ProcessDefinitionStep>();

    /// <summary>The process definition as it stood at the request's submission (D1).</summary>
    public DbSet<MedicalRequestProcessSnapshot> MedicalRequestProcessSnapshots => Set<MedicalRequestProcessSnapshot>();

    /// <summary>One SLA outcome per ended request (SLA tab, S5).</summary>
    public DbSet<MedicalRequestSlaOutcome> MedicalRequestSlaOutcomes => Set<MedicalRequestSlaOutcome>();

    /// <summary>One duration per completed request and step (SLA tab, S5).</summary>
    public DbSet<MedicalRequestStepDuration> MedicalRequestStepDurations => Set<MedicalRequestStepDuration>();

    /// <summary>Each client's SLA performance settings (SLA tab, S12).</summary>
    public DbSet<ClientSlaSettings> ClientSlaSettings => Set<ClientSlaSettings>();

    // The Cost & Coverage tab (medical-request-cost-tab.md).
    public DbSet<ClinicPriceListItem> ClinicPriceListItems => Set<ClinicPriceListItem>();

    public DbSet<ClinicPriceListItemInclusion> ClinicPriceListItemInclusions => Set<ClinicPriceListItemInclusion>();

    public DbSet<MedicalRequestCostEstimate> MedicalRequestCostEstimates => Set<MedicalRequestCostEstimate>();

    public DbSet<MedicalRequestCostEstimateItem> MedicalRequestCostEstimateItems => Set<MedicalRequestCostEstimateItem>();

    public DbSet<ClientCostBenchmark> ClientCostBenchmarks => Set<ClientCostBenchmark>();

    /// <summary>Each edit of a request's details while it waits for approval (E5), append-only.</summary>
    public DbSet<MedicalRequestDetailEdit> MedicalRequestDetailEdits => Set<MedicalRequestDetailEdit>();

    /// <summary>The documents a request needs before it is finalized (F4).</summary>
    public DbSet<FinalDocumentRequirement> FinalDocumentRequirements => Set<FinalDocumentRequirement>();

    /// <summary>The crew members' clearances as finalized (F3).</summary>
    public DbSet<CrewMedicalClearance> CrewMedicalClearances => Set<CrewMedicalClearance>();

    public DbSet<Vessel> Vessels => Set<Vessel>();

    public DbSet<CrewDeployment> CrewDeployments => Set<CrewDeployment>();

    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<MedicalCase> MedicalCases => Set<MedicalCase>();

    public DbSet<MedicalCertificate> MedicalCertificates => Set<MedicalCertificate>();

    public DbSet<ReadinessSnapshot> ReadinessSnapshots => Set<ReadinessSnapshot>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<UserRole> UserRoles => Set<UserRole>();

    /// <summary>Change history (append-only; not client-filtered, readers select the client explicitly).</summary>
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>Access events (append-only; not client-filtered, readers select the client explicitly).</summary>
    public DbSet<AccessLog> AccessLogs => Set<AccessLog>();

    public DbSet<MedicalRequestEvent> MedicalRequestEvents => Set<MedicalRequestEvent>();

    public DbSet<MedicalRequestVersion> MedicalRequestVersions => Set<MedicalRequestVersion>();

    public DbSet<AuditIntegrityCheck> AuditIntegrityChecks => Set<AuditIntegrityCheck>();

    // The Notes & Communication tab (medical-request-audit-communication.md, B1).
    public DbSet<ClinicContact> ClinicContacts => Set<ClinicContact>();

    public DbSet<CommunicationThread> CommunicationThreads => Set<CommunicationThread>();

    public DbSet<CommunicationParticipant> CommunicationParticipants => Set<CommunicationParticipant>();

    public DbSet<CommunicationMessage> CommunicationMessages => Set<CommunicationMessage>();

    public DbSet<CommunicationMessageRevision> CommunicationMessageRevisions => Set<CommunicationMessageRevision>();

    public DbSet<CommunicationMessageAttachment> CommunicationMessageAttachments => Set<CommunicationMessageAttachment>();

    public DbSet<CommunicationMention> CommunicationMentions => Set<CommunicationMention>();

    public DbSet<CommunicationNoteItem> CommunicationNoteItems => Set<CommunicationNoteItem>();

    public DbSet<CommunicationRead> CommunicationReads => Set<CommunicationRead>();

    public DbSet<InAppNotification> InAppNotifications => Set<InAppNotification>();

    public DbSet<ApprovalPolicy> ApprovalPolicies => Set<ApprovalPolicy>();

    public DbSet<ApprovalPolicyStep> ApprovalPolicySteps => Set<ApprovalPolicyStep>();

    public DbSet<ApprovalInstance> ApprovalInstances => Set<ApprovalInstance>();

    public DbSet<ApprovalStepDecision> ApprovalStepDecisions => Set<ApprovalStepDecision>();

    public DbSet<ChangeRequest> ChangeRequests => Set<ChangeRequest>();

    public DbSet<RequestClarification> RequestClarifications => Set<RequestClarification>();

    public DbSet<RequestClarificationRecipient> RequestClarificationRecipients => Set<RequestClarificationRecipient>();

    public DbSet<ChangeRequestAttachment> ChangeRequestAttachments => Set<ChangeRequestAttachment>();

    public DbSet<ChangeReason> ChangeReasons => Set<ChangeReason>();

    public DbSet<EscalationLevel> EscalationLevels => Set<EscalationLevel>();

    public DbSet<EscalationEvent> EscalationEvents => Set<EscalationEvent>();

    // Team Requests (medical-request-tracking.md).
    public DbSet<RequestingUnitMember> RequestingUnitMembers => Set<RequestingUnitMember>();

    public DbSet<MedicalRequestAssignment> MedicalRequestAssignments => Set<MedicalRequestAssignment>();

    public DbSet<MedicalRequestCrewReminder> MedicalRequestCrewReminders => Set<MedicalRequestCrewReminder>();

    public DbSet<MedicalRequestLink> MedicalRequestLinks => Set<MedicalRequestLink>();

    // Crew Medical Records (crew-medical-records.md).
    public DbSet<MedicalRecordEntry> MedicalRecordEntries => Set<MedicalRecordEntry>();

    public DbSet<CrewCertificate> CrewCertificates => Set<CrewCertificate>();

    public DbSet<CrewCertificateWithdrawal> CrewCertificateWithdrawals => Set<CrewCertificateWithdrawal>();

    public DbSet<MedicalRequestRenewal> MedicalRequestRenewals => Set<MedicalRequestRenewal>();

    public DbSet<CrewCertificateType> CrewCertificateTypes => Set<CrewCertificateType>();

    public DbSet<CertificateRequirement> CertificateRequirements => Set<CertificateRequirement>();

    public DbSet<CrewRecordAttachment> CrewRecordAttachments => Set<CrewRecordAttachment>();

    /// <summary>What the entries and certificates come to; changed only by CrewProfiles.</summary>
    public DbSet<CrewMedicalProfile> CrewMedicalProfiles => Set<CrewMedicalProfile>();

    public DbSet<RecordUpdateRequest> RecordUpdateRequests => Set<RecordUpdateRequest>();

    public DbSet<RecordUpdate> RecordUpdates => Set<RecordUpdate>();

    public DbSet<MedicalSummary> MedicalSummaries => Set<MedicalSummary>();

    public DbSet<MedicalSummaryShare> MedicalSummaryShares => Set<MedicalSummaryShare>();

    public DbSet<SummaryTemplate> SummaryTemplates => Set<SummaryTemplate>();

    public DbSet<CrewGeneratedDocument> CrewGeneratedDocuments => Set<CrewGeneratedDocument>();

    public DbSet<DeploymentClearance> DeploymentClearances => Set<DeploymentClearance>();

    public DbSet<CrewMedicalReview> CrewMedicalReviews => Set<CrewMedicalReview>();

    public DbSet<ReviewTask> ReviewTasks => Set<ReviewTask>();

    public DbSet<ComplianceShare> ComplianceShares => Set<ComplianceShare>();

    public DbSet<RecordUpdateReason> RecordUpdateReasons => Set<RecordUpdateReason>();

    /// <summary>Read by the query filters each time a query runs.</summary>
    private int? CurrentClientId => currentClient.ClientId;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Store every enum as its name (e.g. 'ForAction'), so rows are readable in pgAdmin
        // and reordering an enum can never silently change stored meaning.
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ImmunoCareDbContext).Assembly);

        var configureClientOwned = typeof(ImmunoCareDbContext)
            .GetMethod(nameof(ConfigureClientOwned), BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(IClientOwned).IsAssignableFrom(t.ClrType)))
        {
            configureClientOwned.MakeGenericMethod(entityType.ClrType).Invoke(this, [modelBuilder]);
        }
    }

    /// <summary>Links the row to its client and hides other clients' rows from every query.</summary>
    private void ConfigureClientOwned<T>(ModelBuilder modelBuilder)
        where T : class, IClientOwned
    {
        var entity = modelBuilder.Entity<T>();
        entity.HasOne<Client>().WithMany().HasForeignKey(e => e.ClientId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(e => e.ClientId == CurrentClientId);
    }
}
