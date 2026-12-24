using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequestActionApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Request actions, Part 2, Module A2 (medical-request-actions.md, decisions 1 and 3): approval policies and
            // their steps, approval instances and their append-only decisions, change requests with their files, and the
            // reason lists. The seed rows (policies, reasons and the five roles) are added at start-up by the lookup and
            // role syncs, never by this migration, so a client's own changes are never overwritten.
            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.AddColumn<int>(
                name: "ChangeRequestId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApprovalPolicies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ActionType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ConditionCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    NeedsBusinessReview = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalPolicies", x => x.Id);
                    table.UniqueConstraint("AK_ApprovalPolicies_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ApprovalPolicies_Name", "length(btrim(\"Name\")) > 0");
                    table.ForeignKey(
                        name: "FK_ApprovalPolicies_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeReasons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Set = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeReasons", x => x.Id);
                    table.CheckConstraint("CK_ChangeReasons_Code", "\"Code\" ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
                    table.CheckConstraint("CK_ChangeReasons_Name", "length(btrim(\"Name\")) > 0");
                    table.ForeignKey(
                        name: "FK_ChangeReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PayloadVersion = table.Column<int>(type: "integer", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    Before = table.Column<string>(type: "jsonb", nullable: true),
                    ReasonCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ReasonText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ApprovalInstanceId = table.Column<int>(type: "integer", nullable: true),
                    ParentStepKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    EscalationLevel = table.Column<int>(type: "integer", nullable: true),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SubmittedBy = table.Column<int>(type: "integer", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FinishedBy = table.Column<int>(type: "integer", nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    SubmitIdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeRequests", x => x.Id);
                    table.UniqueConstraint("AK_ChangeRequests_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ChangeRequests_Approval", "\"Kind\" = 'Escalation' OR \"Status\" = 'Draft' OR \"Status\" = 'Withdrawn' OR \"ApprovalInstanceId\" IS NOT NULL");
                    table.CheckConstraint("CK_ChangeRequests_Draft", "(\"Status\" = 'Draft') = (\"SubmittedAt\" IS NULL)");
                    table.CheckConstraint("CK_ChangeRequests_Finished", "(\"FinishedAt\" IS NULL) = (\"FinishedBy\" IS NULL)");
                    table.CheckConstraint("CK_ChangeRequests_PayloadVersion", "\"PayloadVersion\" > 0");
                    table.CheckConstraint("CK_ChangeRequests_Submitted", "(\"SubmittedAt\" IS NULL) = (\"SubmittedBy\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_ChangeRequests_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeRequests_MedicalRequests_ClientId_MedicalRequestId",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApprovalPolicySteps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PolicyId = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    ApproverKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ApproverRoleCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ApproverUserId = table.Column<int>(type: "integer", nullable: true),
                    Mode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DueWorkingHours = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalPolicySteps", x => x.Id);
                    table.CheckConstraint("CK_ApprovalPolicySteps_Approver", "(\"ApproverKind\" = 'Role') = (\"ApproverRoleCode\" IS NOT NULL) AND (\"ApproverKind\" = 'User') = (\"ApproverUserId\" IS NOT NULL)");
                    table.CheckConstraint("CK_ApprovalPolicySteps_Due", "\"DueWorkingHours\" > 0");
                    table.CheckConstraint("CK_ApprovalPolicySteps_Level", "\"Level\" > 0");
                    table.ForeignKey(
                        name: "FK_ApprovalPolicySteps_ApprovalPolicies_ClientId_PolicyId",
                        columns: x => new { x.ClientId, x.PolicyId },
                        principalTable: "ApprovalPolicies",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApprovalPolicySteps_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApprovalInstances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ChangeRequestId = table.Column<int>(type: "integer", nullable: false),
                    PolicyId = table.Column<int>(type: "integer", nullable: false),
                    Steps = table.Column<string>(type: "jsonb", nullable: false),
                    ApproverRoleCodes = table.Column<string[]>(type: "text[]", nullable: false),
                    ApproverUserIds = table.Column<int[]>(type: "integer[]", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CurrentLevel = table.Column<int>(type: "integer", nullable: false),
                    LevelActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalInstances", x => x.Id);
                    table.UniqueConstraint("AK_ApprovalInstances_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ApprovalInstances_Finished", "(\"Status\" = 'Pending') = (\"FinishedAt\" IS NULL)");
                    table.CheckConstraint("CK_ApprovalInstances_Level", "\"CurrentLevel\" > 0");
                    table.ForeignKey(
                        name: "FK_ApprovalInstances_ApprovalPolicies_ClientId_PolicyId",
                        columns: x => new { x.ClientId, x.PolicyId },
                        principalTable: "ApprovalPolicies",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApprovalInstances_ChangeRequests_ClientId_ChangeRequestId",
                        columns: x => new { x.ClientId, x.ChangeRequestId },
                        principalTable: "ChangeRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApprovalInstances_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApprovalInstances_MedicalRequests_ClientId_MedicalRequestId",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeRequestAttachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ChangeRequestId = table.Column<int>(type: "integer", nullable: false),
                    AttachmentId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeRequestAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeRequestAttachments_ChangeRequests_ClientId_ChangeRequ~",
                        columns: x => new { x.ClientId, x.ChangeRequestId },
                        principalTable: "ChangeRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeRequestAttachments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeRequestAttachments_MedicalRequestAttachments_ClientId~",
                        columns: x => new { x.ClientId, x.MedicalRequestId, x.AttachmentId },
                        principalTable: "MedicalRequestAttachments",
                        principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeRequestAttachments_MedicalRequests_ClientId_MedicalRe~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApprovalStepDecisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    InstanceId = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Decision = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ContactId = table.Column<int>(type: "integer", nullable: true),
                    DecidedBy = table.Column<int>(type: "integer", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalStepDecisions", x => x.Id);
                    table.CheckConstraint("CK_ApprovalStepDecisions_Contact", "\"ContactId\" IS NULL OR \"Source\" IS NOT NULL");
                    table.CheckConstraint("CK_ApprovalStepDecisions_Reason", "(\"Decision\" = 'Rejected') = (\"ReasonCode\" IS NOT NULL)");
                    table.CheckConstraint("CK_ApprovalStepDecisions_Source", "\"Source\" IS NULL OR \"Decision\" = 'Acknowledged'");
                    table.ForeignKey(
                        name: "FK_ApprovalStepDecisions_ApprovalInstances_ClientId_InstanceId",
                        columns: x => new { x.ClientId, x.InstanceId },
                        principalTable: "ApprovalInstances",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApprovalStepDecisions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApprovalStepDecisions_Users_ClientId_DecidedBy",
                        columns: x => new { x.ClientId, x.DecidedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling', 'medical-examination', 'results-clearance', 'communication', 'change-request')");

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_ChangeRequestId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "ChangeRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ApproverRoleCodes",
                table: "ApprovalInstances",
                column: "ApproverRoleCodes")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ApproverUserIds",
                table: "ApprovalInstances",
                column: "ApproverUserIds")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ClientId_ChangeRequestId",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "ChangeRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ClientId_MedicalRequestId",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "MedicalRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ClientId_PolicyId",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "PolicyId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ClientId_Status",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalPolicies_ClientId_ActionType_Order",
                table: "ApprovalPolicies",
                columns: new[] { "ClientId", "ActionType", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalPolicySteps_ClientId_PolicyId_Level",
                table: "ApprovalPolicySteps",
                columns: new[] { "ClientId", "PolicyId", "Level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalStepDecisions_ClientId_DecidedBy_DecidedAt",
                table: "ApprovalStepDecisions",
                columns: new[] { "ClientId", "DecidedBy", "DecidedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalStepDecisions_ClientId_InstanceId_Level",
                table: "ApprovalStepDecisions",
                columns: new[] { "ClientId", "InstanceId", "Level" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalStepDecisions_IdempotencyKey",
                table: "ApprovalStepDecisions",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeReasons_ClientId_Set_Code",
                table: "ChangeReasons",
                columns: new[] { "ClientId", "Set", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequestAttachments_ClientId_AttachmentId",
                table: "ChangeRequestAttachments",
                columns: new[] { "ClientId", "AttachmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequestAttachments_ClientId_ChangeRequestId",
                table: "ChangeRequestAttachments",
                columns: new[] { "ClientId", "ChangeRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequestAttachments_ClientId_MedicalRequestId_Attachme~",
                table: "ChangeRequestAttachments",
                columns: new[] { "ClientId", "MedicalRequestId", "AttachmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_ClientId_MedicalRequestId_Status",
                table: "ChangeRequests",
                columns: new[] { "ClientId", "MedicalRequestId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_IdempotencyKey",
                table: "ChangeRequests",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_OneChangePending",
                table: "ChangeRequests",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true,
                filter: "\"Status\" = 'PendingApproval' AND \"Kind\" IN ('Edit', 'Reschedule', 'Cancellation')");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_OneDraft",
                table: "ChangeRequests",
                columns: new[] { "ClientId", "MedicalRequestId", "Kind", "CreatedBy" },
                unique: true,
                filter: "\"Status\" = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_OneEscalationOpen",
                table: "ChangeRequests",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true,
                filter: "\"Status\" IN ('Open', 'InReview') AND \"Kind\" = 'Escalation'");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_OneReopenPending",
                table: "ChangeRequests",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true,
                filter: "\"Status\" = 'PendingApproval' AND \"Kind\" = 'Reopen'");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_SubmitIdempotencyKey",
                table: "ChangeRequests",
                columns: new[] { "ClientId", "SubmitIdempotencyKey" },
                unique: true,
                filter: "\"SubmitIdempotencyKey\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_ChangeRequests_ClientId_ChangeRequestId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "ChangeRequestId" },
                principalTable: "ChangeRequests",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            // Decision 1: step decisions are append-only, with the same trigger as the other log tables.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_ApprovalStepDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "ApprovalStepDecisions"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the tables drops the decisions trigger; the shared function stays (AuditLogging owns it). Going down
            // fails on the Stage check if a change request file was uploaded: remove those files first, deliberately.
            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_ChangeRequests_ClientId_ChangeRequestId",
                table: "InAppNotifications");

            migrationBuilder.DropTable(
                name: "ApprovalPolicySteps");

            migrationBuilder.DropTable(
                name: "ApprovalStepDecisions");

            migrationBuilder.DropTable(
                name: "ChangeReasons");

            migrationBuilder.DropTable(
                name: "ChangeRequestAttachments");

            migrationBuilder.DropTable(
                name: "ApprovalInstances");

            migrationBuilder.DropTable(
                name: "ApprovalPolicies");

            migrationBuilder.DropTable(
                name: "ChangeRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_ChangeRequestId",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "ChangeRequestId",
                table: "InAppNotifications");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling', 'medical-examination', 'results-clearance', 'communication')");
        }
    }
}
