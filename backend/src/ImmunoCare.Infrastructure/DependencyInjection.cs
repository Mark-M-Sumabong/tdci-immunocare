using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Notifications;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Reports;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Users;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.Auditing;
using ImmunoCare.Infrastructure.Authentication;
using ImmunoCare.Infrastructure.Authorization;
using ImmunoCare.Infrastructure.Communication;
using ImmunoCare.Infrastructure.Context;
using ImmunoCare.Infrastructure.Clinics;
using ImmunoCare.Infrastructure.CrewRecords;
using ImmunoCare.Infrastructure.Documents;
using ImmunoCare.Infrastructure.Dashboard;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Notifications;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Persistence.Seeding;
using ImmunoCare.Infrastructure.Storage;
using ImmunoCare.Infrastructure.Tracking;
using ImmunoCare.Infrastructure.PemeCertificates;
using ImmunoCare.Infrastructure.Reports;
using ImmunoCare.Infrastructure.Workforce;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ImmunoCare.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "ImmunoCare";

    /// <summary>The configuration section of the Create Medical Request settings.</summary>
    public const string ClinicScheduleSettingsSection = "MedicalRequests";

    /// <summary>
    /// Registers one shared <see cref="NpgsqlDataSource"/> (use it directly with Dapper),
    /// the EF Core context on top of it, and infrastructure services.
    /// The connection string is read lazily, so the API starts without database configuration.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(_ =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Connection string 'ConnectionStrings:{ConnectionStringName}' is not configured.");
            }

            return new NpgsqlDataSourceBuilder(connectionString).Build();
        });

        // One RequestContext per request, readable as both the current client and the current user.
        services.AddScoped<RequestContext>();
        services.AddScoped<ICurrentClient>(sp => sp.GetRequiredService<RequestContext>());
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<RequestContext>());
        services.AddScoped<IRequestOrigin>(sp => sp.GetRequiredService<RequestContext>());
        services.AddScoped<ICurrentChannel>(sp => sp.GetRequiredService<RequestContext>());

        services.AddScoped<AuditingInterceptor>();
        services.AddScoped<ChangeHistoryScope>();
        services.AddScoped<ChangeHistoryInterceptor>();
        services.AddScoped<RequestJournal>();
        services.AddScoped<IRequestJournal>(sp => sp.GetRequiredService<RequestJournal>());
        services.AddScoped<RequestJournalInterceptor>();
        services.AddDbContext<ImmunoCareDbContext>((serviceProvider, options) =>
            options
                .UseNpgsql(serviceProvider.GetRequiredService<NpgsqlDataSource>())
                // In this order: audit fields first, then the change history records the final values.
                .AddInterceptors(
                    serviceProvider.GetRequiredService<AuditingInterceptor>(),
                    serviceProvider.GetRequiredService<ChangeHistoryInterceptor>(),
                    // After the save, in its transaction: the request journal and versions (Module 2 of the audit trail).
                    serviceProvider.GetRequiredService<RequestJournalInterceptor>())
                .UseOpenIddict<int>());

        // Audit trail and access log (Module 12).
        services.AddScoped<IAccessLog, AccessLogWriter>();
        services.AddScoped<IAuditQueries, AuditQueries>();
        services.AddScoped<IRequestJournalBackfill, RequestJournalBackfill>();
        services.AddScoped<IRequestAuditStore, RequestAuditStore>();
        services.AddScoped<IAuditIntegrityStore, AuditIntegrityStore>();
        services.AddScoped<IAuditIntegrityVerifier, AuditIntegrityVerifier>();
        services.AddScoped<IRequestAuditTrail, RequestAuditTrailService>();

        // OpenIddict keeps OAuth applications, authorizations and tokens in this database (integer keys).
        // The token server itself is configured in the Api.
        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore()
                .UseDbContext<ImmunoCareDbContext>()
                .ReplaceDefaultEntities<int>());

        // PBKDF2-HMAC-SHA512 with 210,000 iterations (OWASP recommendation); older hashes are
        // upgraded automatically at the next successful sign-in.
        services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210_000);
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<IUserAccounts, UserAccounts>();
        services.AddScoped<ISystemRoleSync, SystemRoleSync>();
        services.AddScoped<IUserAdministration, UserAdministration>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IClientDirectory, ClientDirectory>();
        services.AddSingleton<SchemaStatus>();
        services.AddScoped<IDatabaseConnectivityCheck, DatabaseConnectivityCheck>();
        // Platform hardening, Module 1: one instance at a time runs the start-up tasks.
        services.AddSingleton<IStartupLock, PostgresStartupLock>();
        services.AddScoped<IDatabaseMigrator, DatabaseMigrator>();
        services.AddScoped<IDemoDataSeeder, DemoDataSeeder>();
        services.AddScoped<IDemoClinicSeeder, DemoClinicSeeder>();
        services.AddScoped<IDemoCostSeeder, DemoCostSeeder>();
        services.AddScoped<IDemoCrewRecordSeeder, DemoCrewRecordSeeder>();
        services.AddScoped<IDemoJoiningSeeder, DemoJoiningSeeder>();
        services.AddScoped<ClientCalendars>();
        services.AddScoped<IDashboardReadiness, DashboardReadiness>();
        services.AddScoped<IReportStore, ReportStore>();
        services.AddScoped<IReportQueries, ReportQueryService>();
        services.AddScoped<IDashboardQueries, DashboardQueries>();

        // Create Medical Request: drafts and the choices Step 1 offers.
        services.AddScoped<IMedicalRequestDraftStore, MedicalRequestDraftStore>();
        services.AddScoped<IRecordRenewals, RecordRenewals>();
        services.AddScoped<IMedicalRequestDrafts, MedicalRequestDraftService>();
        services.AddScoped<IMedicalRequestLookups, MedicalRequestLookups>();
        services.AddScoped<IMedicalRequestRecommendations, MedicalRequestRecommendationService>();
        services.AddScoped<IStandardLookupSync, StandardLookupSync>();
        services.AddScoped<IServiceCoverageStore, ServiceCoverageStore>();
        services.AddScoped<IServiceCoverageDrafts, ServiceCoverageDraftService>();
        services.AddScoped<IServiceCoverageLookups, ServiceCoverageLookups>();
        services.AddScoped<IPackageRecommendations, PackageRecommendationService>();
        services.AddScoped<IStandardServiceCoverageSync, StandardServiceCoverageSync>();

        // Step 3: Clinic & Schedule. MedicalRequests:MinDaysBeforeJoining sets the close-to-joining warning (section 12.7).
        var scheduleSettings = configuration.GetSection(ClinicScheduleSettingsSection).Get<ClinicScheduleSettings>() ?? new ClinicScheduleSettings();
        if (scheduleSettings.MinDaysBeforeJoining < 0)
        {
            throw new InvalidOperationException($"{ClinicScheduleSettingsSection}:MinDaysBeforeJoining must be 0 or more.");
        }

        services.AddSingleton(scheduleSettings);
        services.AddScoped<IClinicScheduleStore, ClinicScheduleStore>();
        services.AddScoped<IClinicScheduleDrafts, ClinicScheduleDraftService>();
        services.AddScoped<IClinicLookups, ClinicLookups>();
        services.AddScoped<IClinicAvailability, ClinicAvailabilityService>();
        services.AddScoped<IScheduleRecommendations, ScheduleRecommendationService>();

        // Clinic Scheduled (medical-request-detail.md, section 10): Scheduling:MaxReschedules limits reschedules (S5).
        var schedulingSettings = configuration.GetSection(SchedulingSettings.Section).Get<SchedulingSettings>() ?? new SchedulingSettings();
        if (schedulingSettings.MaxReschedules < 0)
        {
            throw new InvalidOperationException($"{SchedulingSettings.Section}:MaxReschedules must be 0 or more.");
        }

        if (schedulingSettings.MinRescheduleNoticeWorkingDays < 0)
        {
            throw new InvalidOperationException($"{SchedulingSettings.Section}:MinRescheduleNoticeWorkingDays must be 0 or more.");
        }

        services.AddSingleton(schedulingSettings);
        services.AddScoped<IRequestSchedulingStore, RequestSchedulingStore>();
        services.AddScoped<IRequestScheduling, RequestSchedulingService>();
        services.AddScoped<IScheduleOptionsStore, ScheduleOptionsStore>();
        services.AddScoped<IScheduleOptions, ScheduleOptionsService>();
        services.AddScoped<IStageDocumentStore, StageDocumentStore>();
        services.AddScoped<IStageDocuments, StageDocumentService>();
        services.AddScoped<IRequestExaminationStore, RequestExaminationStore>();
        services.AddScoped<IRequestExamination, RequestExaminationService>();
        services.AddScoped<IRequestResultsStore, RequestResultsStore>();
        services.AddScoped<IRequestResults, RequestResultsService>();
        services.AddScoped<IRequestFinalizationStore, RequestFinalizationStore>();
        services.AddScoped<IRequestFinalization, RequestFinalizationService>();

        // Step 4: Review & Attach (section 13).
        AddAttachmentStorage(services, configuration);
        services.AddSingleton<IAttachmentScanner, AcceptAllScanner>(); // TODO(av-scan)
        services.AddScoped<IAttachmentStore, AttachmentStore>();
        services.AddScoped<IMedicalRequestAttachments, AttachmentService>();
        services.AddScoped<ISubmissionReadiness, SubmissionReadinessService>();
        services.AddScoped<IReviewDrafts, ReviewDraftService>();

        // Step 5: Submit Request & Confirmation (section 14).
        services.AddScoped<ISubmissionStore, SubmissionStore>();
        services.AddScoped<ISubmitMedicalRequests, SubmitMedicalRequestService>();
        services.AddScoped<ISubmissionConfirmationStore, SubmissionConfirmationStore>();
        services.AddScoped<ISubmissionConfirmations, SubmissionConfirmationService>();
        services.AddScoped<ISubmittedRequests, SubmittedRequests>();

        // Request Full Details (medical-request-detail.md). ICurrentPermissions (the viewer's permissions) comes from
        // the host: the API reads them from the access token.
        services.AddScoped<IRequestDetailStore, RequestDetailStore>();
        services.AddScoped<IRequestDetails, RequestDetailService>();
        services.AddScoped<IWorkingCalendars, WorkingCalendars>();
        services.AddScoped<IRequestViewHistory, RequestViewHistory>();

        // The Notes & Communication tab (medical-request-audit-communication.md, Part B). Updates to crew are outbox
        // rows only: nothing can reach crew members, so they stay "Queued". TODO(crew-notifications).
        services.AddScoped<CommunicationAccess>();
        services.AddScoped<ICommunicationStore, CommunicationStore>();
        services.AddScoped<ICommunicationReadStore, CommunicationReadStore>();
        services.AddScoped<ICommunicationCommands, CommunicationService>();
        services.AddScoped<ICommunicationQueries, CommunicationQueryService>();
        services.AddScoped<INotificationInboxStore, NotificationInboxStore>();
        services.AddScoped<INotificationInbox, NotificationInboxService>();
        services.AddScoped<ICommunicationFileStore, CommunicationFileStore>();
        services.AddScoped<ICommunicationFiles, CommunicationFileService>();

        // The outbox dispatcher (outbox-dispatcher.md): in-app notices from outbox messages. The API's worker runs it.
        var dispatcherSettings = configuration.GetSection(OutboxDispatcherSettings.Section).Get<OutboxDispatcherSettings>() ?? new OutboxDispatcherSettings();
        if (dispatcherSettings.PollSeconds < 1 || dispatcherSettings.MaxAgeHours < 1)
        {
            throw new InvalidOperationException($"{OutboxDispatcherSettings.Section}:PollSeconds and MaxAgeHours must be 1 or more.");
        }

        services.AddSingleton(dispatcherSettings);
        services.AddSingleton<OutboxMetrics>();
        services.AddScoped<IOutboxDispatchStore, OutboxDispatchStore>();
        services.AddScoped<IOutboxDispatcher, OutboxDispatcher>();

        // Request actions (medical-request-actions.md, Part 2). Each kind's handler is registered by its part (B to E).
        services.AddScoped<IChangeRequestStore, ChangeRequestStore>();
        services.AddScoped<IChangeRequestReadStore, ChangeRequestReadStore>();
        services.AddScoped<IApprovalQueueStore, ApprovalQueueStore>();
        services.AddScoped<IChangeRequestCommands, ChangeRequestService>();
        services.AddScoped<IChangeRequestQueries, ChangeRequestQueryService>();
        services.AddScoped<IApprovalQueueQueries, ApprovalQueueService>();
        services.AddScoped<IRequestEditStore, RequestEditStore>();
        services.AddScoped<IChangeRequestKindHandler, EditChangeHandler>();
        services.AddScoped<IEditPreviews, EditPreviewService>();
        services.AddScoped<IRequestRescheduleStore, RequestRescheduleStore>();
        services.AddScoped<RescheduleImpact>();
        services.AddScoped<IChangeRequestKindHandler, RescheduleChangeHandler>();
        services.AddScoped<IReschedulePreviews, ReschedulePreviewService>();
        services.AddScoped<EscalationImpact>();
        services.AddScoped<IChangeRequestKindHandler, EscalationChangeHandler>();
        services.AddScoped<IEscalationPreviews, EscalationPreviewService>();
        services.AddScoped<IEscalationCommands, EscalationService>();
        services.AddScoped<IRequestCancellationStore, RequestCancellationStore>();
        services.AddScoped<IChangeRequestKindHandler, CancellationChangeHandler>();
        services.AddScoped<ICancellationPreviews, CancellationPreviewService>();

        // Reopen:WithinDays limits how long after its cancellation a request can be reopened (decision 16).
        var reopenSettings = configuration.GetSection(ReopenSettings.Section).Get<ReopenSettings>() ?? new ReopenSettings();
        if (reopenSettings.WithinDays < 0)
        {
            throw new InvalidOperationException($"{ReopenSettings.Section}:WithinDays must be 0 or more.");
        }

        services.AddSingleton(reopenSettings);
        services.AddScoped<IRequestReopenStore, RequestReopenStore>();
        services.AddScoped<IChangeRequestKindHandler, ReopenChangeHandler>();

        // The My Requests list (medical-request-list.md). The access log is written by the API (L8).
        services.AddScoped<IRequestListStore, RequestListStore>();
        services.AddScoped<IRequestLists, RequestListService>();

        // Team Requests (medical-request-tracking.md). The access log is written by the API; only the counts are cached.
        services.AddMemoryCache();
        services.AddSingleton<ITrackingCountCache, TrackingCountCache>();
        services.AddScoped<IRequestTrackingStore, RequestTrackingStore>();
        services.AddScoped<IRequestTracking, RequestTrackingService>();
        services.AddScoped<IRequestPreviews, RequestPreviewService>();
        services.AddScoped<IRequestTrackingViewStore, RequestTrackingViewStore>();
        services.AddScoped<IRequestTrackingViews, RequestTrackingViewService>();
        services.AddScoped<ITrackingTabs, TrackingTabService>();
        services.AddScoped<IRelatedActions, RelatedActionsService>();
        services.AddScoped<ITrackingStore, TrackingStore>();
        services.AddScoped<ITrackingCommands, TrackingCommandService>();
        services.AddScoped<IAssignableUsers, AssignableUsers>();
        services.AddScoped<IRequestingUnitTeams, RequestingUnitTeams>();

        // Crew Medical Records (crew-medical-records.md). The access log is written by the API; only the tiles are cached.
        services.AddScoped<ICrewRecordStore, CrewRecordStore>();
        services.AddScoped<ICrewRecordQueries, CrewRecordQueryService>();
        services.AddScoped<IWorkforceStore, WorkforceStore>();
        services.AddScoped<IWorkforceQueries, WorkforceQueryService>();
        services.AddScoped<IClinicDirectoryStore, ClinicDirectoryStore>();
        services.AddScoped<IClinicDirectory, ClinicDirectoryService>();
        services.AddScoped<IClinicChangeStore, ClinicChangeStore>();
        services.AddScoped<IClinicChanges, ClinicChangeService>();
        services.AddScoped<IPemeStore, PemeStore>();
        services.AddScoped<IPemeCertificateQueries, PemeCertificateQueryService>();
        services.AddScoped<IRecordUpdateStore, RecordUpdateStore>();
        services.AddScoped<IRecordUpdateCommands, RecordUpdateService>();
        services.AddScoped<IRecordRequestStore, RecordRequestStore>();
        services.AddScoped<IRecordRequestQueries, RecordRequestQueryService>();
        services.AddScoped<ICrewRecordMaintenance, CrewRecordMaintenance>();
        services.AddScoped<IRecordDraftStore, RecordDraftStore>();
        services.AddScoped<IRecordDrafts, RecordDraftService>();
        services.AddScoped<IRecordChangeStore, RecordChangeStore>();
        services.AddScoped<IRecordChanges, RecordChangeService>();
        services.AddScoped<IMedicalSummaryStore, MedicalSummaryStore>();
        services.AddScoped<IMedicalSummaries, MedicalSummaryService>();
        services.AddSingleton<ISummaryPdfWriter, SummaryPdfWriter>();
        services.AddScoped<IComplianceStore, ComplianceStore>();
        services.AddScoped<IComplianceReports, ComplianceReportService>();
        services.AddScoped<IReviewTasks, ReviewTaskService>();
        services.AddSingleton<ICompliancePdfWriter, CompliancePdfWriter>();
        services.AddScoped<IDeploymentClearanceStore, DeploymentClearanceStore>();
        services.AddScoped<IDeploymentClearances, DeploymentClearanceService>();
        services.AddSingleton<IClearancePdfWriter, ClearancePdfWriter>();

        // The approval decision (section 9.3). TODO(clinic-integration) delivers MedicalRequestApproved to the clinic; the
        // outbox dispatcher tells the requester about either decision.
        services.AddScoped<IRequestDecisionStore, RequestDecisionStore>();
        services.AddScoped<IRequestDecisions, RequestDecisionService>();

        // The Approvals queue (medical-request-actions.md, Part 3). Only the tiles are cached.
        services.AddScoped<IApprovalWorklistStore, ApprovalWorklistStore>();
        services.AddScoped<IApprovalWorklistQueries, ApprovalWorklistService>();
        services.AddScoped<IApprovalSummaryStore, ApprovalSummaryStore>();
        services.AddScoped<IApprovalSummaries, ApprovalSummaryService>();
        services.AddScoped<IApprovalsDashboardStore, ApprovalsDashboardStore>();
        services.AddScoped<IApprovalsDashboard, ApprovalsDashboardService>();
        services.AddScoped<IBulkDecisions, BulkDecisionService>();

        // Clarifications:ResponseWorkingHours and MaxRounds (decision 5), for business review.
        var clarificationSettings = configuration.GetSection(ClarificationSettings.Section).Get<ClarificationSettings>() ?? new ClarificationSettings();
        if (clarificationSettings.ResponseWorkingHours < 1 || clarificationSettings.MaxRounds < 1)
        {
            throw new InvalidOperationException($"{ClarificationSettings.Section}:ResponseWorkingHours and MaxRounds must be 1 or more.");
        }

        services.AddSingleton(clarificationSettings);
        services.AddScoped<IClarificationStore, ClarificationStore>();
        services.AddScoped<IClarificationReadStore, ClarificationReadStore>();
        services.AddScoped<IClarificationCommands, ClarificationCommandService>();
        services.AddScoped<IClarificationQueries, ClarificationQueryService>();
        services.AddScoped<IRequestActionStore, RequestActionStore>();
        services.AddScoped<IRequestActions, RequestActionService>();

        // Document verification (medical-request-document-verification.md).
        services.AddScoped<IDocumentReviewStore, DocumentReviewStore>();
        services.AddScoped<IDocumentReviews, DocumentReviewService>();
        services.AddScoped<IDocumentsTabStore, DocumentsTabStore>();
        services.AddScoped<IProcessTrackingStore, ProcessTrackingStore>();
        services.AddScoped<ISlaPerformanceStore, SlaPerformanceStore>();
        services.AddScoped<ICostCoverageStore, CostCoverageStore>();
        services.AddScoped<ISlaOutcomeBackfill, SlaOutcomeBackfill>();
        services.AddScoped<ICostEstimateBackfill, CostEstimateBackfill>();

        return services;
    }

    /// <summary>
    /// The file storage chosen by Attachments:Storage:Provider (section 13.2). An unknown provider, or ObjectStorage
    /// (not built yet), fails here at start-up. LocalDisk checks its folder when first used, so commands that never
    /// touch files (e.g. --migrate) don't need it configured; the API resolves it at start-up.
    /// </summary>
    private static void AddAttachmentStorage(IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(AttachmentStorageOptions.Section).Get<AttachmentStorageOptions>() ?? new AttachmentStorageOptions();
        switch (options.Provider)
        {
            case AttachmentStorageOptions.Providers.LocalDisk:
                services.AddSingleton<IFileStorage>(sp => new LocalDiskFileStorage(
                    LocalDiskFileStorage.RootPathFrom(options), sp.GetRequiredService<ILogger<LocalDiskFileStorage>>()));
                break;
            case AttachmentStorageOptions.Providers.InMemory:
                services.AddSingleton<IFileStorage, InMemoryFileStorage>();
                break;
            case AttachmentStorageOptions.Providers.ObjectStorage:
                // TODO(object-storage): an S3/Azure Blob provider once its SDK is approved (section 13.2).
                throw new InvalidOperationException(
                    $"{AttachmentStorageOptions.Section}:Provider '{AttachmentStorageOptions.Providers.ObjectStorage}' is not available yet: it needs the "
                    + "cloud provider's SDK, which hasn't been approved. Use LocalDisk on an encrypted volume.");
            default:
                throw new InvalidOperationException(
                    $"{AttachmentStorageOptions.Section}:Provider must be {AttachmentStorageOptions.Providers.LocalDisk}, {AttachmentStorageOptions.Providers.ObjectStorage} "
                    + $"or {AttachmentStorageOptions.Providers.InMemory}.");
        }
    }
}
