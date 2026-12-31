using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecordUpdates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_OneDraft",
                table: "MedicalRecordEntries");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_OneUpdateDraft",
                table: "MedicalRecordEntries");

            migrationBuilder.AddColumn<int>(
                name: "RecordUpdateId",
                table: "MedicalRecordEntries",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "MedicalRequestId",
                table: "ApprovalInstances",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<int>(
                name: "ChangeRequestId",
                table: "ApprovalInstances",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "RecordUpdateId",
                table: "ApprovalInstances",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CrewMedicalReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    NextReviewOn = table.Column<DateOnly>(type: "date", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewMedicalReviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrewMedicalReviews_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewMedicalReviews_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecordUpdates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CertificateId = table.Column<int>(type: "integer", nullable: true),
                    EntryId = table.Column<int>(type: "integer", nullable: true),
                    ReasonCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    NeededBy = table.Column<DateOnly>(type: "date", nullable: true),
                    Priority = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DeploymentId = table.Column<int>(type: "integer", nullable: true),
                    ClosesRequest = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Number = table.Column<string>(type: "character varying(21)", maxLength: 21, nullable: true),
                    Changes = table.Column<string>(type: "jsonb", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SubmitKey = table.Column<Guid>(type: "uuid", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedBy = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordUpdates", x => x.Id);
                    table.UniqueConstraint("AK_RecordUpdates_ClientId_CrewMemberId_Id", x => new { x.ClientId, x.CrewMemberId, x.Id });
                    table.UniqueConstraint("AK_RecordUpdates_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_RecordUpdates_Closed", "(\"Status\" IN ('Draft', 'PendingApproval')) = (\"ClosedAt\" IS NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL)");
                    table.CheckConstraint("CK_RecordUpdates_Subject", "CASE \"Type\" WHEN 'Add' THEN \"CertificateId\" IS NULL AND \"EntryId\" IS NULL WHEN 'Correct' THEN (\"CertificateId\" IS NULL) <> (\"EntryId\" IS NULL) ELSE \"CertificateId\" IS NOT NULL AND \"EntryId\" IS NULL END");
                    table.CheckConstraint("CK_RecordUpdates_Submitted", "(\"Status\" = 'Draft') = (\"Number\" IS NULL) AND (\"Number\" IS NULL) = (\"SubmittedAt\" IS NULL) AND (\"Number\" IS NULL) = (\"SubmitKey\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_RecordUpdates_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdates_CrewCertificates_ClientId_CrewMemberId_Certif~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.CertificateId },
                        principalTable: "CrewCertificates",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdates_CrewDeployments_ClientId_CrewMemberId_Deploym~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.DeploymentId },
                        principalTable: "CrewDeployments",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdates_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdates_MedicalRecordEntries_ClientId_CrewMemberId_En~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.EntryId },
                        principalTable: "MedicalRecordEntries",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdates_Users_ClientId_ClosedBy",
                        columns: x => new { x.ClientId, x.ClosedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ', 'CMR', 'MRU')");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ClientId_CrewMemberId_RecordUpdateId",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CrewMemberId", "RecordUpdateId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_OneDraft",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CreatedBy", "CrewMemberId", "Kind" },
                unique: true,
                filter: "\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NULL AND \"RecordUpdateId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_OneUpdateDraft",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CreatedBy", "CrewMemberId" },
                unique: true,
                filter: "\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NOT NULL AND \"RecordUpdateId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_RecordUpdate",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "RecordUpdateId" },
                unique: true,
                filter: "\"RecordUpdateId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalInstances_ClientId_RecordUpdateId",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "RecordUpdateId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApprovalInstances_Subject",
                table: "ApprovalInstances",
                sql: "(\"ChangeRequestId\" IS NULL) = (\"MedicalRequestId\" IS NULL) AND (\"ChangeRequestId\" IS NULL) <> (\"RecordUpdateId\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalReviews_ClientId_CrewMemberId",
                table: "CrewMedicalReviews",
                columns: new[] { "ClientId", "CrewMemberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalReviews_ClientId_NextReviewOn",
                table: "CrewMedicalReviews",
                columns: new[] { "ClientId", "NextReviewOn" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_ClientId_ClosedBy",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "ClosedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_ClientId_CrewMemberId_CertificateId",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "CrewMemberId", "CertificateId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_ClientId_CrewMemberId_DeploymentId",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "CrewMemberId", "DeploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_ClientId_CrewMemberId_EntryId",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "CrewMemberId", "EntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_ClientId_CrewMemberId_Status",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "CrewMemberId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_ClientId_Number",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "Number" },
                unique: true,
                filter: "\"Number\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_ClientId_SubmitKey",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "SubmitKey" },
                unique: true,
                filter: "\"SubmitKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_OneDraft",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "CreatedBy", "CrewMemberId" },
                unique: true,
                filter: "\"Status\" = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_OnePendingCertificate",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "CertificateId" },
                unique: true,
                filter: "\"Status\" = 'PendingApproval' AND \"CertificateId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdates_OnePendingEntry",
                table: "RecordUpdates",
                columns: new[] { "ClientId", "EntryId" },
                unique: true,
                filter: "\"Status\" = 'PendingApproval' AND \"EntryId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_ApprovalInstances_RecordUpdates_ClientId_RecordUpdateId",
                table: "ApprovalInstances",
                columns: new[] { "ClientId", "RecordUpdateId" },
                principalTable: "RecordUpdates",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRecordEntries_RecordUpdate",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CrewMemberId", "RecordUpdateId" },
                principalTable: "RecordUpdates",
                principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before knows neither these approvals nor their policy, and would take an update's draft for one of
            // the wizard's. Records that updates made stay.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE update_drafts ON COMMIT DROP AS
                    SELECT "Id" FROM "MedicalRecordEntries" WHERE "RecordUpdateId" IS NOT NULL AND "Status" = 'Draft';
                DELETE FROM "CrewCertificateWithdrawals" WHERE "EntryId" IN (SELECT "Id" FROM update_drafts);
                DELETE FROM "CrewCertificates" WHERE "EntryId" IN (SELECT "Id" FROM update_drafts);
                DELETE FROM "CrewRecordAttachments" WHERE "EntryId" IN (SELECT "Id" FROM update_drafts);
                DELETE FROM "MedicalRecordEntries" WHERE "Id" IN (SELECT "Id" FROM update_drafts);
                ALTER TABLE "ApprovalStepDecisions" DISABLE TRIGGER USER;
                DELETE FROM "ApprovalStepDecisions" d USING "ApprovalInstances" i WHERE i."Id" = d."InstanceId" AND i."RecordUpdateId" IS NOT NULL;
                ALTER TABLE "ApprovalStepDecisions" ENABLE TRIGGER USER;
                DELETE FROM "ApprovalInstances" WHERE "RecordUpdateId" IS NOT NULL;
                DELETE FROM "ApprovalPolicySteps" s USING "ApprovalPolicies" p WHERE p."Id" = s."PolicyId" AND p."ActionType" = 'RecordUpdate';
                DELETE FROM "ApprovalPolicies" WHERE "ActionType" = 'RecordUpdate';
                DELETE FROM "RequestNumberCounters" WHERE "Series" = 'MRU';
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ApprovalInstances_RecordUpdates_ClientId_RecordUpdateId",
                table: "ApprovalInstances");

            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRecordEntries_RecordUpdate",
                table: "MedicalRecordEntries");

            migrationBuilder.DropTable(
                name: "CrewMedicalReviews");

            migrationBuilder.DropTable(
                name: "RecordUpdates");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_ClientId_CrewMemberId_RecordUpdateId",
                table: "MedicalRecordEntries");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_OneDraft",
                table: "MedicalRecordEntries");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_OneUpdateDraft",
                table: "MedicalRecordEntries");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_RecordUpdate",
                table: "MedicalRecordEntries");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalInstances_ClientId_RecordUpdateId",
                table: "ApprovalInstances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ApprovalInstances_Subject",
                table: "ApprovalInstances");

            migrationBuilder.DropColumn(
                name: "RecordUpdateId",
                table: "MedicalRecordEntries");

            migrationBuilder.DropColumn(
                name: "RecordUpdateId",
                table: "ApprovalInstances");

            migrationBuilder.AlterColumn<int>(
                name: "MedicalRequestId",
                table: "ApprovalInstances",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ChangeRequestId",
                table: "ApprovalInstances",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ', 'CMR')");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_OneDraft",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CreatedBy", "CrewMemberId", "Kind" },
                unique: true,
                filter: "\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_OneUpdateDraft",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CreatedBy", "CrewMemberId" },
                unique: true,
                filter: "\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NOT NULL");
        }
    }
}
