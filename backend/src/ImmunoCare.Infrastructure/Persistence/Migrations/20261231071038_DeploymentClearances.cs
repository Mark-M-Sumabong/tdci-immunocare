using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeploymentClearances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ApprovalInstances_Subject",
                table: "ApprovalInstances");

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "Users",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeploymentClearanceId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecordUpdateId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "MedicalSummaryId",
                table: "CrewGeneratedDocuments",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "DeploymentClearanceId",
                table: "CrewGeneratedDocuments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ClearanceMaxMonths",
                table: "Clients",
                type: "integer",
                nullable: false,
                defaultValue: 12);

            migrationBuilder.AddColumn<int>(
                name: "DeploymentClearanceId",
                table: "ApprovalInstances",
                type: "integer",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_CrewDeployments_ClientId_Id",
                table: "CrewDeployments",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.CreateTable(
                name: "DeploymentClearances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    ReplacesId = table.Column<int>(type: "integer", nullable: true),
                    DeploymentId = table.Column<int>(type: "integer", nullable: true),
                    DeploymentType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Vessel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Position = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    JoinDate = table.Column<DateOnly>(type: "date", nullable: true),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Restrictions = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    WithRestrictions = table.Column<bool>(type: "boolean", nullable: false),
                    ApproverId = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ApproverName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    ApproverTitle = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Number = table.Column<string>(type: "character varying(21)", maxLength: 21, nullable: true),
                    VerificationCode = table.Column<string>(type: "character(16)", fixedLength: true, maxLength: 16, nullable: true),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IssuedBy = table.Column<int>(type: "integer", nullable: true),
                    NotifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedBy = table.Column<int>(type: "integer", nullable: true),
                    RevokeReasonCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    RevokeNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentClearances", x => x.Id);
                    table.UniqueConstraint("AK_DeploymentClearances_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_DeploymentClearances_Approver", "\"ApprovedAt\" IS NULL OR \"ApproverId\" <> \"CreatedBy\"");
                    table.CheckConstraint("CK_DeploymentClearances_Issued", "\"Status\" NOT IN ('Issued', 'Revoked') OR (\"ApprovedAt\" IS NOT NULL AND \"ApproverName\" IS NOT NULL AND \"ApproverTitle\" IS NOT NULL AND \"Number\" IS NOT NULL AND \"VerificationCode\" IS NOT NULL AND \"IssuedAt\" IS NOT NULL AND \"ValidFrom\" IS NOT NULL AND \"ValidUntil\" IS NOT NULL)");
                    table.CheckConstraint("CK_DeploymentClearances_Revoked", "(\"Status\" = 'Revoked') = (\"RevokeReasonCode\" IS NOT NULL)");
                    table.CheckConstraint("CK_DeploymentClearances_Validity", "\"Status\" = 'Draft' OR \"ValidFrom\" <= \"ValidUntil\"");
                    table.ForeignKey(
                        name: "FK_DeploymentClearances_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentClearances_CrewDeployments_ClientId_DeploymentId",
                        columns: x => new { x.ClientId, x.DeploymentId },
                        principalTable: "CrewDeployments",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentClearances_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentClearances_DeploymentClearances_ClientId_Replaces~",
                        columns: x => new { x.ClientId, x.ReplacesId },
                        principalTable: "DeploymentClearances",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentClearances_Users_ClientId_ApproverId",
                        columns: x => new { x.ClientId, x.ApproverId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentClearances_Users_ClientId_ClosedBy",
                        columns: x => new { x.ClientId, x.ClosedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentClearances_Users_ClientId_IssuedBy",
                        columns: x => new { x.ClientId, x.IssuedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ', 'CMR', 'MRU', 'MSU', 'DCL')");

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_DeploymentClearanceId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "DeploymentClearanceId" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_RecordUpdateId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "RecordUpdateId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications",
                sql: "num_nonnulls(\"MedicalRequestId\", \"RecordUpdateRequestId\", \"MedicalSummaryId\", \"RecordUpdateId\", \"DeploymentClearanceId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_CrewGeneratedDocuments_ClientId_DeploymentClearanceId",
                table: "CrewGeneratedDocuments",
                columns: new[] { "ClientId", "DeploymentClearanceId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrewGeneratedDocuments_Subject",
                table: "CrewGeneratedDocuments",
                sql: "num_nonnulls(\"MedicalSummaryId\", \"DeploymentClearanceId\") = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_ClearanceMaxMonths",
                table: "Clients",
                sql: "\"ClearanceMaxMonths\" BETWEEN 1 AND 24");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ClientId_DeploymentClearanceId",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "DeploymentClearanceId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApprovalInstances_Subject",
                table: "ApprovalInstances",
                sql: "(\"ChangeRequestId\" IS NULL) = (\"MedicalRequestId\" IS NULL) AND num_nonnulls(\"ChangeRequestId\", \"RecordUpdateId\", \"DeploymentClearanceId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_ClientId_ApproverId",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "ApproverId" });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_ClientId_ClosedBy",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "ClosedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_ClientId_CrewMemberId_IssuedAt",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "CrewMemberId", "IssuedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_ClientId_DeploymentId",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "DeploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_ClientId_IssuedBy",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "IssuedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_ClientId_Number",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_ClientId_ReplacesId",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "ReplacesId" });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentClearances_Open",
                table: "DeploymentClearances",
                columns: new[] { "ClientId", "CrewMemberId" },
                unique: true,
                filter: "\"Status\" IN ('Draft', 'PendingApproval', 'Approved')");

            migrationBuilder.AddForeignKey(
                name: "FK_ApprovalInstances_DeploymentClearances_ClientId_DeploymentC~",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "DeploymentClearanceId" },
                principalTable: "DeploymentClearances",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CrewGeneratedDocuments_DeploymentClearances_ClientId_Deploy~",
                table: "CrewGeneratedDocuments",
                columns: new[] { "ClientId", "DeploymentClearanceId" },
                principalTable: "DeploymentClearances",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_DeploymentClearances_ClientId_Deployment~",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "DeploymentClearanceId" },
                principalTable: "DeploymentClearances",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_RecordUpdates_ClientId_RecordUpdateId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "RecordUpdateId" },
                principalTable: "RecordUpdates",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before knows none of these. The clearances are lost, and so are their files' keys.
            migrationBuilder.Sql("""
                DELETE FROM "InAppNotifications" WHERE "DeploymentClearanceId" IS NOT NULL OR "RecordUpdateId" IS NOT NULL;
                DELETE FROM "CrewGeneratedDocuments" WHERE "DeploymentClearanceId" IS NOT NULL;
                ALTER TABLE "ApprovalStepDecisions" DISABLE TRIGGER USER;
                DELETE FROM "ApprovalStepDecisions" d USING "ApprovalInstances" i WHERE i."Id" = d."InstanceId" AND i."DeploymentClearanceId" IS NOT NULL;
                ALTER TABLE "ApprovalStepDecisions" ENABLE TRIGGER USER;
                DELETE FROM "ApprovalInstances" WHERE "DeploymentClearanceId" IS NOT NULL;
                DELETE FROM "ApprovalPolicySteps" s USING "ApprovalPolicies" p WHERE p."Id" = s."PolicyId" AND p."ActionType" = 'DeploymentClearance';
                DELETE FROM "ApprovalPolicies" WHERE "ActionType" = 'DeploymentClearance';
                DELETE FROM "RequestNumberCounters" WHERE "Series" = 'DCL';
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ApprovalInstances_DeploymentClearances_ClientId_DeploymentC~",
                table: "ApprovalInstances");

            migrationBuilder.DropForeignKey(
                name: "FK_CrewGeneratedDocuments_DeploymentClearances_ClientId_Deploy~",
                table: "CrewGeneratedDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_DeploymentClearances_ClientId_Deployment~",
                table: "InAppNotifications");

            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_RecordUpdates_ClientId_RecordUpdateId",
                table: "InAppNotifications");

            migrationBuilder.DropTable(
                name: "DeploymentClearances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_DeploymentClearanceId",
                table: "InAppNotifications");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_RecordUpdateId",
                table: "InAppNotifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications");

            migrationBuilder.DropIndex(
                name: "IX_CrewGeneratedDocuments_ClientId_DeploymentClearanceId",
                table: "CrewGeneratedDocuments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrewGeneratedDocuments_Subject",
                table: "CrewGeneratedDocuments");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_CrewDeployments_ClientId_Id",
                table: "CrewDeployments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_ClearanceMaxMonths",
                table: "Clients");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalInstances_ClientId_DeploymentClearanceId",
                table: "ApprovalInstances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ApprovalInstances_Subject",
                table: "ApprovalInstances");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DeploymentClearanceId",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "RecordUpdateId",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "DeploymentClearanceId",
                table: "CrewGeneratedDocuments");

            migrationBuilder.DropColumn(
                name: "ClearanceMaxMonths",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "DeploymentClearanceId",
                table: "ApprovalInstances");

            migrationBuilder.AlterColumn<int>(
                name: "MedicalSummaryId",
                table: "CrewGeneratedDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ', 'CMR', 'MRU', 'MSU')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications",
                sql: "num_nonnulls(\"MedicalRequestId\", \"RecordUpdateRequestId\", \"MedicalSummaryId\") = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApprovalInstances_Subject",
                table: "ApprovalInstances",
                sql: "(\"ChangeRequestId\" IS NULL) = (\"MedicalRequestId\" IS NULL) AND (\"ChangeRequestId\" IS NULL) <> (\"RecordUpdateId\" IS NULL)");
        }
    }
}
