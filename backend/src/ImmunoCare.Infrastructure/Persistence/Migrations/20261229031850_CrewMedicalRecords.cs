using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Crew Medical Records (crew-medical-records.md, decisions 1, 3, 8 and 11): the tables, and the lookups of the clients
    /// that exist now. Values are fixed here (not read from code) so this migration always does the same thing; clients
    /// created later get them from the start-up syncs. Each statement adds only what is missing. The records of requests
    /// finalized earlier are written afterwards by the same code as Finalize (<c>ICrewRecordMaintenance</c>), after
    /// <c>--migrate</c> and at start-up. No request, clearance or grant is changed.
    /// </summary>
    public partial class CrewMedicalRecords : Migration
    {
        /// <summary>Decision 3 (TODO(product-review): marked for business and medical review).</summary>
        private const string CertificateTypesSql = """
            INSERT INTO "CrewCertificateTypes"
                ("ClientId", "Code", "Name", "SortOrder", "IsActive", "NeedsExpiry", "NeedsOutcome", "UsesClearanceValidity", "AllowsSeveral", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, v.needs_expiry, v.needs_outcome, v.uses_clearance_validity, v.allows_several, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('MEDICAL_CERTIFICATE', 'Medical Certificate', 10, TRUE, FALSE, TRUE, FALSE),
                ('FIT_TO_WORK_CLEARANCE', 'Fit-to-Work Clearance', 20, TRUE, FALSE, TRUE, FALSE),
                ('VACCINATION', 'Vaccination / Immunization', 30, FALSE, FALSE, FALSE, FALSE),
                ('DRUG_ALCOHOL_TEST', 'Drug & Alcohol Test', 40, FALSE, TRUE, FALSE, FALSE),
                ('SPECIAL_EXAM', 'Special Exam / Diagnostics', 50, FALSE, FALSE, FALSE, FALSE),
                ('OTHER', 'Other Certificate', 90, FALSE, FALSE, FALSE, TRUE)
            ) AS v(code, name, sort_order, needs_expiry, needs_outcome, uses_clearance_validity, allows_several)
            WHERE NOT EXISTS (SELECT 1 FROM "CrewCertificateTypes" t WHERE t."ClientId" = c."Id" AND t."Code" = v.code);
            """;

        /// <summary>The requirements matrix (TODO(product-review)): only for a client with no rows yet, in one statement.</summary>
        private const string RequirementsSql = """
            INSERT INTO "CertificateRequirements" ("ClientId", "CertificateTypeId", "IsCritical", "Condition", "IsActive", "CreatedAt")
            SELECT t."ClientId", t."Id", v.is_critical, v.condition, TRUE, now()
            FROM "CrewCertificateTypes" t
            JOIN (VALUES
                ('MEDICAL_CERTIFICATE', TRUE, NULL),
                ('FIT_TO_WORK_CLEARANCE', TRUE, NULL),
                ('VACCINATION', FALSE, '{"all":[{"input":"flagState","op":"in","values":["PA"]}],"note":"flag-state"}')
            ) AS v(code, is_critical, condition) ON v.code = t."Code"
            WHERE NOT EXISTS (SELECT 1 FROM "CertificateRequirements" r WHERE r."ClientId" = t."ClientId");
            """;

        /// <summary>Decision 11: why someone asks for an update. Codes only reach notices, never free text.</summary>
        private const string UpdateReasonsSql = """
            INSERT INTO "RecordUpdateReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('certificate-expiring', 'Certificate is expiring', 10),
                ('certificate-missing', 'Certificate is missing', 20),
                ('information-outdated', 'Information is out of date', 30),
                ('document-unreadable', 'Document can''t be read', 40),
                ('other', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "RecordUpdateReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = v.code);
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.AlterColumn<int>(
                name: "MedicalRequestId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "RecordUpdateRequestId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecordComplianceTargetPercent",
                table: "Clients",
                type: "integer",
                nullable: false,
                defaultValue: 95);

            migrationBuilder.CreateTable(
                name: "CrewCertificateTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    NeedsExpiry = table.Column<bool>(type: "boolean", nullable: false),
                    NeedsOutcome = table.Column<bool>(type: "boolean", nullable: false),
                    UsesClearanceValidity = table.Column<bool>(type: "boolean", nullable: false),
                    AllowsSeveral = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultMonths = table.Column<int>(type: "integer", nullable: true),
                    MaxMonths = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewCertificateTypes", x => x.Id);
                    table.UniqueConstraint("AK_CrewCertificateTypes_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_CrewCertificateTypes_Code", "\"Code\" ~ '^[A-Z0-9_]+$'");
                    table.CheckConstraint("CK_CrewCertificateTypes_Months", "(\"DefaultMonths\" IS NULL OR \"DefaultMonths\" >= 1) AND (\"MaxMonths\" IS NULL OR \"MaxMonths\" >= COALESCE(\"DefaultMonths\", 1)) AND (NOT \"UsesClearanceValidity\" OR (\"DefaultMonths\" IS NULL AND \"MaxMonths\" IS NULL))");
                    table.ForeignKey(
                        name: "FK_CrewCertificateTypes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRecordEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RecordNumber = table.Column<string>(type: "character varying(21)", maxLength: 21, nullable: true),
                    Purpose = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    PurposeOtherText = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Coverage = table.Column<string[]>(type: "text[]", nullable: false),
                    CoverageOtherText = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    NoIncidentsDeclared = table.Column<bool>(type: "boolean", nullable: false),
                    ExamDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ClinicId = table.Column<int>(type: "integer", nullable: true),
                    ExternalProvider = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    PhysicianName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    PhysicianLicense = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    DecidesStatus = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    RestrictionSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReviewNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: true),
                    SupersedesEntryId = table.Column<int>(type: "integer", nullable: true),
                    ConfirmedBy = table.Column<int>(type: "integer", nullable: true),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRecordEntries", x => x.Id);
                    table.UniqueConstraint("AK_MedicalRecordEntries_ClientId_CrewMemberId_Id", x => new { x.ClientId, x.CrewMemberId, x.Id });
                    table.CheckConstraint("CK_MedicalRecordEntries_Created", "(\"Status\" = 'Draft') = (\"RecordNumber\" IS NULL) AND (\"Status\" = 'Draft') = (\"ConfirmedBy\" IS NULL) AND (\"Status\" = 'Draft') = (\"ConfirmedAt\" IS NULL) AND (\"Status\" = 'Draft') = (\"IdempotencyKey\" IS NULL)");
                    table.CheckConstraint("CK_MedicalRecordEntries_Exam", "(\"Kind\" = 'CertificateFiling' AND \"Outcome\" IS NULL) OR (\"Kind\" = 'MedicalRecord' AND (\"Status\" = 'Draft' OR (\"Purpose\" IS NOT NULL AND \"ExamDate\" IS NOT NULL AND \"Outcome\" IS NOT NULL AND (\"Outcome\" <> 'FitWithRestrictions' OR \"RestrictionSummary\" IS NOT NULL))))");
                    table.ForeignKey(
                        name: "FK_MedicalRecordEntries_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRecordEntries_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRecordEntries_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRecordEntries_MedicalRecordEntries_ClientId_CrewMemb~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.SupersedesEntryId },
                        principalTable: "MedicalRecordEntries",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRecordEntries_MedicalRequests_ClientId_MedicalReques~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRecordEntries_Users_ClientId_ConfirmedBy",
                        columns: x => new { x.ClientId, x.ConfirmedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecordUpdateReasons",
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
                    table.PrimaryKey("PK_RecordUpdateReasons", x => x.Id);
                    table.CheckConstraint("CK_RecordUpdateReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_RecordUpdateReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CertificateRequirements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CertificateTypeId = table.Column<int>(type: "integer", nullable: false),
                    IsCritical = table.Column<bool>(type: "boolean", nullable: false),
                    Condition = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateRequirements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificateRequirements_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CertificateRequirements_CrewCertificateTypes_ClientId_Certi~",
                        columns: x => new { x.ClientId, x.CertificateTypeId },
                        principalTable: "CrewCertificateTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrewMedicalProfiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    CurrentEntryId = table.Column<int>(type: "integer", nullable: true),
                    MedicalStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CriticalMissing = table.Column<bool>(type: "boolean", nullable: false),
                    NonCriticalMissing = table.Column<bool>(type: "boolean", nullable: false),
                    CriticalExpiry = table.Column<DateOnly>(type: "date", nullable: true),
                    NonCriticalExpiry = table.Column<DateOnly>(type: "date", nullable: true),
                    NextExpiry = table.Column<DateOnly>(type: "date", nullable: true),
                    ClearanceValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    RequiredTypeIds = table.Column<List<int>>(type: "integer[]", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewMedicalProfiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrewMedicalProfiles_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewMedicalProfiles_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewMedicalProfiles_MedicalRecordEntries_ClientId_CrewMembe~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.CurrentEntryId },
                        principalTable: "MedicalRecordEntries",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrewRecordAttachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    EntryId = table.Column<int>(type: "integer", nullable: false),
                    DocumentTypeId = table.Column<int>(type: "integer", nullable: false),
                    Coverage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    OriginalFileName = table.Column<string>(type: "character varying(130)", maxLength: 130, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewRecordAttachments", x => x.Id);
                    table.UniqueConstraint("AK_CrewRecordAttachments_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_CrewRecordAttachments_Deleted", "(\"DeletedAt\" IS NULL) = (\"DeletedBy\" IS NULL)");
                    table.CheckConstraint("CK_CrewRecordAttachments_Size", "\"SizeBytes\" > 0");
                    table.ForeignKey(
                        name: "FK_CrewRecordAttachments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewRecordAttachments_DocumentTypes_ClientId_DocumentTypeId",
                        columns: x => new { x.ClientId, x.DocumentTypeId },
                        principalTable: "DocumentTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewRecordAttachments_MedicalRecordEntries_ClientId_CrewMem~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.EntryId },
                        principalTable: "MedicalRecordEntries",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewRecordAttachments_Users_ClientId_DeletedBy",
                        columns: x => new { x.ClientId, x.DeletedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecordUpdateRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RequestedBy = table.Column<int>(type: "integer", nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AssigneeUserId = table.Column<int>(type: "integer", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ClosedBy = table.Column<int>(type: "integer", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FulfilledByEntryId = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecordUpdateRequests", x => x.Id);
                    table.UniqueConstraint("AK_RecordUpdateRequests_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_RecordUpdateRequests_Closed", "(\"Status\" = 'Open') = (\"ClosedAt\" IS NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL) AND (\"FulfilledByEntryId\" IS NULL OR \"Status\" = 'Fulfilled')");
                    table.ForeignKey(
                        name: "FK_RecordUpdateRequests_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdateRequests_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdateRequests_MedicalRecordEntries_ClientId_CrewMemb~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.FulfilledByEntryId },
                        principalTable: "MedicalRecordEntries",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdateRequests_Users_ClientId_AssigneeUserId",
                        columns: x => new { x.ClientId, x.AssigneeUserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdateRequests_Users_ClientId_ClosedBy",
                        columns: x => new { x.ClientId, x.ClosedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecordUpdateRequests_Users_ClientId_RequestedBy",
                        columns: x => new { x.ClientId, x.RequestedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrewCertificates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    EntryId = table.Column<int>(type: "integer", nullable: false),
                    CertificateTypeId = table.Column<int>(type: "integer", nullable: false),
                    Issuer = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CrewRecordAttachmentId = table.Column<int>(type: "integer", nullable: true),
                    MedicalRequestAttachmentId = table.Column<int>(type: "integer", nullable: true),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: true),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ReplacedById = table.Column<int>(type: "integer", nullable: true),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WithdrawnBy = table.Column<int>(type: "integer", nullable: true),
                    WithdrawnReason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewCertificates", x => x.Id);
                    table.UniqueConstraint("AK_CrewCertificates_ClientId_CrewMemberId_CertificateTypeId_Id", x => new { x.ClientId, x.CrewMemberId, x.CertificateTypeId, x.Id });
                    table.CheckConstraint("CK_CrewCertificates_File", "\"CrewRecordAttachmentId\" IS NULL OR \"MedicalRequestAttachmentId\" IS NULL");
                    table.CheckConstraint("CK_CrewCertificates_Request", "(\"MedicalRequestId\" IS NULL) = (\"MedicalRequestAttachmentId\" IS NULL)");
                    table.CheckConstraint("CK_CrewCertificates_State", "(\"State\" = 'Replaced') = (\"ReplacedById\" IS NOT NULL) AND (\"State\" = 'Withdrawn') = (\"WithdrawnAt\" IS NOT NULL) AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawnBy\" IS NULL) AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawnReason\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_CrewCertificates_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificates_CrewCertificateTypes_ClientId_CertificateT~",
                        columns: x => new { x.ClientId, x.CertificateTypeId },
                        principalTable: "CrewCertificateTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificates_CrewCertificates_ClientId_CrewMemberId_Cer~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.CertificateTypeId, x.ReplacedById },
                        principalTable: "CrewCertificates",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "CertificateTypeId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificates_CrewRecordAttachments_ClientId_CrewRecordA~",
                        columns: x => new { x.ClientId, x.CrewRecordAttachmentId },
                        principalTable: "CrewRecordAttachments",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificates_MedicalRecordEntries_ClientId_CrewMemberId~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.EntryId },
                        principalTable: "MedicalRecordEntries",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificates_MedicalRequestAttachments_ClientId_Medical~",
                        columns: x => new { x.ClientId, x.MedicalRequestId, x.MedicalRequestAttachmentId },
                        principalTable: "MedicalRequestAttachments",
                        principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificates_Users_ClientId_WithdrawnBy",
                        columns: x => new { x.ClientId, x.WithdrawnBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ', 'CMR')");

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_RecordUpdateRequestId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "RecordUpdateRequestId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications",
                sql: "(\"MedicalRequestId\" IS NULL) <> (\"RecordUpdateRequestId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_RecordComplianceTargetPercent",
                table: "Clients",
                sql: "\"RecordComplianceTargetPercent\" BETWEEN 1 AND 100");

            migrationBuilder.CreateIndex(
                name: "IX_CertificateRequirements_ClientId_CertificateTypeId",
                table: "CertificateRequirements",
                columns: new[] { "ClientId", "CertificateTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_ClientId_CrewMemberId_CertificateTypeId_Re~",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CrewMemberId", "CertificateTypeId", "ReplacedById" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_ClientId_CrewMemberId_EntryId",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CrewMemberId", "EntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_ClientId_CrewMemberId_State",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CrewMemberId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_ClientId_CrewRecordAttachmentId",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CrewRecordAttachmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_ClientId_MedicalRequestId_MedicalRequestAt~",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "MedicalRequestId", "MedicalRequestAttachmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_ClientId_WithdrawnBy",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "WithdrawnBy" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_Expiry",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CertificateTypeId", "ExpiresOn" },
                filter: "\"State\" = 'Current'");

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificateTypes_ClientId_Code",
                table: "CrewCertificateTypes",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalProfiles_ClientId_CrewMemberId",
                table: "CrewMedicalProfiles",
                columns: new[] { "ClientId", "CrewMemberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalProfiles_ClientId_CrewMemberId_CurrentEntryId",
                table: "CrewMedicalProfiles",
                columns: new[] { "ClientId", "CrewMemberId", "CurrentEntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalProfiles_ClientId_CriticalMissing_CriticalExpiry",
                table: "CrewMedicalProfiles",
                columns: new[] { "ClientId", "CriticalMissing", "CriticalExpiry" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalProfiles_ClientId_MedicalStatus",
                table: "CrewMedicalProfiles",
                columns: new[] { "ClientId", "MedicalStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalProfiles_ClientId_NextExpiry",
                table: "CrewMedicalProfiles",
                columns: new[] { "ClientId", "NextExpiry" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewRecordAttachments_Active",
                table: "CrewRecordAttachments",
                columns: new[] { "ClientId", "EntryId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CrewRecordAttachments_ClientId_CrewMemberId_EntryId",
                table: "CrewRecordAttachments",
                columns: new[] { "ClientId", "CrewMemberId", "EntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewRecordAttachments_ClientId_DeletedBy",
                table: "CrewRecordAttachments",
                columns: new[] { "ClientId", "DeletedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewRecordAttachments_ClientId_DocumentTypeId",
                table: "CrewRecordAttachments",
                columns: new[] { "ClientId", "DocumentTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewRecordAttachments_StorageKey",
                table: "CrewRecordAttachments",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ActiveRequest",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true,
                filter: "\"MedicalRequestId\" IS NOT NULL AND \"Status\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ClientId_ClinicId",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "ClinicId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ClientId_ConfirmedBy",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "ConfirmedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ClientId_CrewMemberId_Status_ExamDate",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CrewMemberId", "Status", "ExamDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ClientId_CrewMemberId_SupersedesEntryId",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CrewMemberId", "SupersedesEntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ClientId_RecordNumber",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "RecordNumber" },
                unique: true,
                filter: "\"RecordNumber\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_IdempotencyKey",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL AND \"Source\" <> 'MedicalRequest'");

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdateReasons_ClientId_Code",
                table: "RecordUpdateReasons",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdateRequests_ClientId_AssigneeUserId",
                table: "RecordUpdateRequests",
                columns: new[] { "ClientId", "AssigneeUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdateRequests_ClientId_ClosedBy",
                table: "RecordUpdateRequests",
                columns: new[] { "ClientId", "ClosedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdateRequests_ClientId_CrewMemberId_FulfilledByEntry~",
                table: "RecordUpdateRequests",
                columns: new[] { "ClientId", "CrewMemberId", "FulfilledByEntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdateRequests_ClientId_IdempotencyKey",
                table: "RecordUpdateRequests",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdateRequests_ClientId_RequestedBy",
                table: "RecordUpdateRequests",
                columns: new[] { "ClientId", "RequestedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_RecordUpdateRequests_OneOpen",
                table: "RecordUpdateRequests",
                columns: new[] { "ClientId", "CrewMemberId" },
                unique: true,
                filter: "\"Status\" = 'Open'");

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_RecordUpdateRequests_ClientId_RecordUpda~",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "RecordUpdateRequestId" },
                principalTable: "RecordUpdateRequests",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(CertificateTypesSql);
            migrationBuilder.Sql(RequirementsSql);
            migrationBuilder.Sql(UpdateReasonsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // What the old schema can't hold: notices about crew records, and the record numbers' counters.
            migrationBuilder.Sql("""
                DELETE FROM "InAppNotifications" WHERE "MedicalRequestId" IS NULL;
                DELETE FROM "RequestNumberCounters" WHERE "Series" = 'CMR';
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_RecordUpdateRequests_ClientId_RecordUpda~",
                table: "InAppNotifications");

            migrationBuilder.DropTable(
                name: "CertificateRequirements");

            migrationBuilder.DropTable(
                name: "CrewCertificates");

            migrationBuilder.DropTable(
                name: "CrewMedicalProfiles");

            migrationBuilder.DropTable(
                name: "RecordUpdateReasons");

            migrationBuilder.DropTable(
                name: "RecordUpdateRequests");

            migrationBuilder.DropTable(
                name: "CrewCertificateTypes");

            migrationBuilder.DropTable(
                name: "CrewRecordAttachments");

            migrationBuilder.DropTable(
                name: "MedicalRecordEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_RecordUpdateRequestId",
                table: "InAppNotifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_RecordComplianceTargetPercent",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "RecordUpdateRequestId",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "RecordComplianceTargetPercent",
                table: "Clients");

            migrationBuilder.AlterColumn<int>(
                name: "MedicalRequestId",
                table: "InAppNotifications",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ')");
        }
    }
}
