using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReviewAttach : Migration
    {
        /// <summary>
        /// The standard document types (as in StandardDocumentTypes on 2026-12-07) for every existing client, and the
        /// four the standard PEME package requires, for a package that has none yet (section 13.5). Each statement adds
        /// only what is missing, so running it again changes nothing. Values are fixed here (not read from code) so
        /// this migration always does the same thing; clients created later get them from the start-up sync. No
        /// requests or grants are touched, and no attachments exist before this migration.
        /// </summary>
        private const string StandardDocumentTypesSql = """
            INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('CREW_INFO_SHEET', 'Crew Information Sheet', 10),
                ('PREVIOUS_MEDICAL_RECORD', 'Previous Medical Record', 20),
                ('VALID_ID_PASSPORT', 'Valid ID / Passport', 30),
                ('VACCINATION_RECORD', 'Vaccination Record', 40),
                ('OTHER', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "DocumentTypes" t WHERE t."ClientId" = c."Id" AND t."Code" = v.code);

            -- Only for a standard PEME package without required types yet, so a client's own list is never changed.
            INSERT INTO "PackageRequiredDocumentTypes" ("ClientId", "PackageId", "DocumentTypeId", "CreatedAt")
            SELECT m."ClientId", m."Id", t."Id", now()
            FROM "MedicalPackages" m
            JOIN "DocumentTypes" t ON t."ClientId" = m."ClientId"
                AND t."Code" IN ('CREW_INFO_SHEET', 'PREVIOUS_MEDICAL_RECORD', 'VALID_ID_PASSPORT', 'VACCINATION_RECORD')
            WHERE m."Code" = 'PEME-SEAFARER-STD'
              AND NOT EXISTS (SELECT 1 FROM "PackageRequiredDocumentTypes" r WHERE r."ClientId" = m."ClientId" AND r."PackageId" = m."Id");
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DocumentTypes",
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
                    table.PrimaryKey("PK_DocumentTypes", x => x.Id);
                    table.UniqueConstraint("AK_DocumentTypes_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_DocumentTypes_Code", "\"Code\" ~ '^[A-Z0-9_]+$'");
                    table.ForeignKey(
                        name: "FK_DocumentTypes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestAttachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    DocumentTypeId = table.Column<int>(type: "integer", nullable: false),
                    OriginalFileName = table.Column<string>(type: "character varying(130)", maxLength: 130, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IncludeInRequest = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestAttachments", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestAttachments_ContentType", "\"ContentType\" IN ('application/pdf', 'image/jpeg', 'image/png')");
                    table.CheckConstraint("CK_MedicalRequestAttachments_Deleted", "\"DeletedBy\" IS NULL OR \"DeletedAt\" IS NOT NULL");
                    table.CheckConstraint("CK_MedicalRequestAttachments_OriginalFileName", "length(btrim(\"OriginalFileName\")) > 0");
                    table.CheckConstraint("CK_MedicalRequestAttachments_Sha256", "\"Sha256\" ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("CK_MedicalRequestAttachments_SizeBytes", "\"SizeBytes\" BETWEEN 1 AND 10485760");
                    table.ForeignKey(
                        name: "FK_MedicalRequestAttachments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestAttachments_DocumentTypes_ClientId_DocumentTy~",
                        columns: x => new { x.ClientId, x.DocumentTypeId },
                        principalTable: "DocumentTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestAttachments_MedicalRequests_ClientId_MedicalR~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PackageRequiredDocumentTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PackageId = table.Column<int>(type: "integer", nullable: false),
                    DocumentTypeId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackageRequiredDocumentTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PackageRequiredDocumentTypes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PackageRequiredDocumentTypes_DocumentTypes_ClientId_Documen~",
                        columns: x => new { x.ClientId, x.DocumentTypeId },
                        principalTable: "DocumentTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PackageRequiredDocumentTypes_MedicalPackages_ClientId_Packa~",
                        columns: x => new { x.ClientId, x.PackageId },
                        principalTable: "MedicalPackages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentTypes_ClientId_Code",
                table: "DocumentTypes",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAttachments_Active",
                table: "MedicalRequestAttachments",
                columns: new[] { "ClientId", "MedicalRequestId", "Sha256" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAttachments_ClientId_DocumentTypeId",
                table: "MedicalRequestAttachments",
                columns: new[] { "ClientId", "DocumentTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAttachments_StorageKey",
                table: "MedicalRequestAttachments",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PackageRequiredDocumentTypes_ClientId_DocumentTypeId",
                table: "PackageRequiredDocumentTypes",
                columns: new[] { "ClientId", "DocumentTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PackageRequiredDocumentTypes_ClientId_PackageId_DocumentTyp~",
                table: "PackageRequiredDocumentTypes",
                columns: new[] { "ClientId", "PackageId", "DocumentTypeId" },
                unique: true);

            migrationBuilder.Sql(StandardDocumentTypesSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MedicalRequestAttachments");

            migrationBuilder.DropTable(
                name: "PackageRequiredDocumentTypes");

            migrationBuilder.DropTable(
                name: "DocumentTypes");
        }
    }
}
