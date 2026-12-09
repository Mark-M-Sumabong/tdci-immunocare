using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResultsClearance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.AddColumn<string>(
                name: "Clearance",
                table: "MedicalRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ClearanceValidUntil",
                table: "MedicalRequests",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MedicalResult",
                table: "MedicalRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RestrictionSummary",
                table: "MedicalRequests",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResultsRecordedAt",
                table: "MedicalRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResultsRecordedBy",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResultsReleasedAt",
                table: "MedicalRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResultCode",
                table: "MedicalRequestProcedures",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResultRecordedAt",
                table: "MedicalRequestProcedures",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResultRecordedBy",
                table: "MedicalRequestProcedures",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResultStatus",
                table: "MedicalRequestProcedures",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_MedicalRequestAttachments_ClientId_MedicalRequestId_Id",
                table: "MedicalRequestAttachments",
                columns: new[] { "ClientId", "MedicalRequestId", "Id" });

            migrationBuilder.CreateTable(
                name: "ClearanceValidityRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: true),
                    DefaultMonths = table.Column<int>(type: "integer", nullable: false),
                    MaxMonths = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClearanceValidityRules", x => x.Id);
                    table.CheckConstraint("CK_ClearanceValidityRules_Months", "\"DefaultMonths\" BETWEEN 1 AND \"MaxMonths\" AND \"MaxMonths\" <= 60");
                    table.ForeignKey(
                        name: "FK_ClearanceValidityRules_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClearanceValidityRules_MedicalRequestPurposes_ClientId_Purp~",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestResultChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    IsCorrection = table.Column<bool>(type: "boolean", nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    MedicalResult = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Clearance = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RestrictionSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ResultsReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClearanceValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    ProcedureResults = table.Column<string>(type: "jsonb", nullable: false),
                    DocumentIds = table.Column<string>(type: "jsonb", nullable: false),
                    ChangedBy = table.Column<int>(type: "integer", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestResultChanges", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestResultChanges_Clearance", "(\"MedicalResult\" IS NULL OR ((\"MedicalResult\" = 'FitToWork' AND \"Clearance\" = 'Cleared') OR (\"MedicalResult\" = 'FitWithRestrictions' AND \"Clearance\" IN ('ConditionallyCleared', 'NotCleared')) OR (\"MedicalResult\" = 'Unfit' AND \"Clearance\" = 'NotCleared') OR (\"MedicalResult\" = 'PendingFurtherEvaluation' AND \"Clearance\" = 'Pending'))) AND (\"MedicalResult\" IS NULL OR (\"MedicalResult\" = 'FitWithRestrictions') = (\"RestrictionSummary\" IS NOT NULL)) AND (\"Clearance\" IS NULL OR (\"Clearance\" IN ('Cleared', 'ConditionallyCleared')) = (\"ClearanceValidUntil\" IS NOT NULL))");
                    table.CheckConstraint("CK_MedicalRequestResultChanges_Reason", "\"IsCorrection\" = (\"ReasonCode\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_MedicalRequestResultChanges_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestResultChanges_MedicalRequests_ClientId_Medica~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestResultDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestAttachmentId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestResultDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalRequestResultDocuments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestResultDocuments_MedicalRequestAttachments_Cli~",
                        columns: x => new { x.ClientId, x.MedicalRequestId, x.MedicalRequestAttachmentId },
                        principalTable: "MedicalRequestAttachments",
                        principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestResultDocuments_MedicalRequests_ClientId_Medi~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ResultCodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SuggestedStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResultCodes", x => x.Id);
                    table.CheckConstraint("CK_ResultCodes_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.CheckConstraint("CK_ResultCodes_Kind", "\"Kind\" NOT IN ('Evaluation', 'Deliverable')");
                    table.ForeignKey(
                        name: "FK_ResultCodes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ResultCorrectionReasons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResultCorrectionReasons", x => x.Id);
                    table.CheckConstraint("CK_ResultCorrectionReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_ResultCorrectionReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_Clearance",
                table: "MedicalRequests",
                sql: "(\"MedicalResult\" IS NULL OR ((\"MedicalResult\" = 'FitToWork' AND \"Clearance\" = 'Cleared') OR (\"MedicalResult\" = 'FitWithRestrictions' AND \"Clearance\" IN ('ConditionallyCleared', 'NotCleared')) OR (\"MedicalResult\" = 'Unfit' AND \"Clearance\" = 'NotCleared') OR (\"MedicalResult\" = 'PendingFurtherEvaluation' AND \"Clearance\" = 'Pending'))) AND (\"MedicalResult\" IS NULL OR (\"MedicalResult\" = 'FitWithRestrictions') = (\"RestrictionSummary\" IS NOT NULL)) AND (\"Clearance\" IS NULL OR (\"Clearance\" IN ('Cleared', 'ConditionallyCleared')) = (\"ClearanceValidUntil\" IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_Results",
                table: "MedicalRequests",
                sql: "(\"ResultsRecordedAt\" IS NULL) = (\"ResultsRecordedBy\" IS NULL) AND (\"ResultsRecordedAt\" IS NULL) = (\"MedicalResult\" IS NULL) AND (\"ResultsRecordedAt\" IS NULL) = (\"Clearance\" IS NULL) AND (\"ResultsRecordedAt\" IS NULL) = (\"ResultsReleasedAt\" IS NULL) AND (\"ResultsRecordedAt\" IS NULL OR \"CheckedInAt\" IS NOT NULL) AND (\"ResultsRecordedAt\" IS NULL OR \"Stage\" IN ('ForReview', 'Completed')) AND (\"ResultsReleasedAt\" IS NULL OR \"ResultsReleasedAt\" <= \"ResultsRecordedAt\")");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestProcedures_Result",
                table: "MedicalRequestProcedures",
                sql: "(\"ResultCode\" IS NULL) = (\"ResultStatus\" IS NULL) AND (\"ResultCode\" IS NULL) = (\"ResultRecordedAt\" IS NULL) AND (\"ResultCode\" IS NULL) = (\"ResultRecordedBy\" IS NULL) AND (\"ResultCode\" IS NULL OR \"Status\" = 'Completed')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling', 'medical-examination', 'results-clearance')");

            migrationBuilder.CreateIndex(
                name: "IX_ClearanceValidityRules_ClientDefault",
                table: "ClearanceValidityRules",
                column: "ClientId",
                unique: true,
                filter: "\"PurposeId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClearanceValidityRules_Purpose",
                table: "ClearanceValidityRules",
                columns: new[] { "ClientId", "PurposeId" },
                unique: true,
                filter: "\"PurposeId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestResultChanges_ClientId_MedicalRequestId_Chang~",
                table: "MedicalRequestResultChanges",
                columns: new[] { "ClientId", "MedicalRequestId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestResultChanges_IdempotencyKey",
                table: "MedicalRequestResultChanges",
                columns: new[] { "ClientId", "MedicalRequestId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestResultDocuments_ClientId_MedicalRequestId_Med~",
                table: "MedicalRequestResultDocuments",
                columns: new[] { "ClientId", "MedicalRequestId", "MedicalRequestAttachmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ResultCodes_ClientId_Kind_Code",
                table: "ResultCodes",
                columns: new[] { "ClientId", "Kind", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ResultCorrectionReasons_ClientId_Code",
                table: "ResultCorrectionReasons",
                columns: new[] { "ClientId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClearanceValidityRules");

            migrationBuilder.DropTable(
                name: "MedicalRequestResultChanges");

            migrationBuilder.DropTable(
                name: "MedicalRequestResultDocuments");

            migrationBuilder.DropTable(
                name: "ResultCodes");

            migrationBuilder.DropTable(
                name: "ResultCorrectionReasons");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_Clearance",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_Results",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestProcedures_Result",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_MedicalRequestAttachments_ClientId_MedicalRequestId_Id",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "Clearance",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ClearanceValidUntil",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "MedicalResult",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "RestrictionSummary",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ResultsRecordedAt",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ResultsRecordedBy",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ResultsReleasedAt",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ResultCode",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropColumn(
                name: "ResultRecordedAt",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropColumn(
                name: "ResultRecordedBy",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropColumn(
                name: "ResultStatus",
                table: "MedicalRequestProcedures");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling', 'medical-examination')");
        }
    }
}
