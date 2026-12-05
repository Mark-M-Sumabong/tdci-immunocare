using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MedicalRequestServiceCoverage : Migration
    {
        /// <summary>
        /// The standard service types and the standard PEME package (as in StandardServiceCoverage on 2026-12-06) for
        /// every existing client. Each statement adds only what is missing, so running it again changes nothing.
        /// Values are fixed here (not read from code) so this migration always does the same thing; clients created
        /// later get them from StandardServiceCoverageSync. Existing requests and grants are not touched.
        /// </summary>
        private const string StandardServiceCoverageSql = """
            INSERT INTO "MedicalServiceTypes" ("ClientId", "Code", "Name", "Description", "RequiresOtherText", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.description, v.requires_other_text, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('PEME', 'PEME', 'Pre-Employment Medical Examination', FALSE, 10),
                ('FIT-TO-WORK', 'Fit to Work', 'Return to Work / Fitness Check', FALSE, 20),
                ('PERIODIC', 'Periodic Medical', 'Annual / Regular', FALSE, 30),
                ('VACCINATION', 'Vaccination', 'Immunization', FALSE, 40),
                ('DIAGNOSTIC', 'Diagnostic Tests', 'X-ray, ECG, Lab, etc.', FALSE, 50),
                ('OTHER', 'Other Medical', 'Specify', TRUE, 90)
            ) AS v(code, name, description, requires_other_text, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "MedicalServiceTypes" s WHERE s."ClientId" = c."Id" AND s."Code" = v.code);

            -- The package, for clients that have the PEME purpose and service type.
            INSERT INTO "MedicalPackages" ("ClientId", "Code", "Name", "PurposeId", "SortOrder", "IsActive", "CreatedAt")
            SELECT p."ClientId", 'PEME-SEAFARER-STD', 'Standard PEME Package – Seafarer (STCW / Flag State Compliant)', p."Id", 10, TRUE, now()
            FROM "MedicalRequestPurposes" p
            JOIN "MedicalServiceTypes" s ON s."ClientId" = p."ClientId" AND s."Code" = 'PEME'
            WHERE p."Code" = 'PEME'
              AND NOT EXISTS (SELECT 1 FROM "MedicalPackages" m WHERE m."ClientId" = p."ClientId" AND m."Code" = 'PEME-SEAFARER-STD');

            INSERT INTO "MedicalPackageServiceTypes" ("ClientId", "PackageId", "ServiceTypeId", "CreatedAt")
            SELECT m."ClientId", m."Id", s."Id", now()
            FROM "MedicalPackages" m
            JOIN "MedicalServiceTypes" s ON s."ClientId" = m."ClientId" AND s."Code" = 'PEME'
            WHERE m."Code" = 'PEME-SEAFARER-STD'
              AND NOT EXISTS (SELECT 1 FROM "MedicalPackageServiceTypes" x WHERE x."ClientId" = m."ClientId" AND x."PackageId" = m."Id");

            -- Inclusions only for a package that has none yet, so a client's own list is never changed.
            INSERT INTO "MedicalPackageInclusions" ("ClientId", "PackageId", "Name", "IsConditional", "SortOrder", "CreatedAt")
            SELECT m."ClientId", m."Id", v.name, v.is_conditional, v.sort_order, now()
            FROM "MedicalPackages" m
            CROSS JOIN (VALUES
                ('Medical History & Physical Exam', FALSE, 10),
                ('Laboratory Tests (CBC, Urinalysis, etc.)', FALSE, 20),
                ('Chest X-ray', FALSE, 30),
                ('ECG', FALSE, 40),
                ('Vision & Hearing Test', FALSE, 50),
                ('Drug & Alcohol Test', TRUE, 60),
                ('Seafarer Medical Certificate (STCW / Flag State)', FALSE, 70),
                ('Digital Results to ImmunoCare', FALSE, 80)
            ) AS v(name, is_conditional, sort_order)
            WHERE m."Code" = 'PEME-SEAFARER-STD'
              AND NOT EXISTS (SELECT 1 FROM "MedicalPackageInclusions" i WHERE i."ClientId" = m."ClientId" AND i."PackageId" = m."Id");
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CompanySharePercent",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CoverageOverriddenFromPolicy",
                table: "MedicalRequests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CoverageType",
                table: "MedicalRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PackageId",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_MedicalRequests_ClientId_Id",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.CreateTable(
                name: "CoveragePolicies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: true),
                    CoverageType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CompanySharePercent = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoveragePolicies", x => x.Id);
                    table.CheckConstraint("CK_CoveragePolicies_CompanySharePercent", "(\"CoverageType\" = 'PartiallyCovered') = (\"CompanySharePercent\" IS NOT NULL) AND (\"CompanySharePercent\" IS NULL OR \"CompanySharePercent\" BETWEEN 1 AND 99)");
                    table.ForeignKey(
                        name: "FK_CoveragePolicies_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CoveragePolicies_MedicalRequestPurposes_ClientId_PurposeId",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalPackages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PurposeId = table.Column<int>(type: "integer", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalPackages", x => x.Id);
                    table.UniqueConstraint("AK_MedicalPackages_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_MedicalPackages_Code", "\"Code\" ~ '^[A-Z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_MedicalPackages_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalPackages_MedicalRequestPurposes_ClientId_PurposeId",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalServiceTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RequiresOtherText = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalServiceTypes", x => x.Id);
                    table.UniqueConstraint("AK_MedicalServiceTypes_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_MedicalServiceTypes_Code", "\"Code\" ~ '^[A-Z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_MedicalServiceTypes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalPackageInclusions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PackageId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsConditional = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalPackageInclusions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalPackageInclusions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalPackageInclusions_MedicalPackages_ClientId_PackageId",
                        columns: x => new { x.ClientId, x.PackageId },
                        principalTable: "MedicalPackages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MedicalPackageServiceTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PackageId = table.Column<int>(type: "integer", nullable: false),
                    ServiceTypeId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalPackageServiceTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalPackageServiceTypes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalPackageServiceTypes_MedicalPackages_ClientId_Package~",
                        columns: x => new { x.ClientId, x.PackageId },
                        principalTable: "MedicalPackages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MedicalPackageServiceTypes_MedicalServiceTypes_ClientId_Ser~",
                        columns: x => new { x.ClientId, x.ServiceTypeId },
                        principalTable: "MedicalServiceTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestServices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ServiceTypeId = table.Column<int>(type: "integer", nullable: false),
                    OtherText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestServices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalRequestServices_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestServices_MedicalRequests_ClientId_MedicalRequ~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MedicalRequestServices_MedicalServiceTypes_ClientId_Service~",
                        columns: x => new { x.ClientId, x.ServiceTypeId },
                        principalTable: "MedicalServiceTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_PackageId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "PackageId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_CompanySharePercent",
                table: "MedicalRequests",
                sql: "\"CompanySharePercent\" IS NULL OR (\"CoverageType\" = 'PartiallyCovered' AND \"CompanySharePercent\" BETWEEN 1 AND 99)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_CoverageOverriddenFromPolicy",
                table: "MedicalRequests",
                sql: "NOT \"CoverageOverriddenFromPolicy\" OR \"CoverageType\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CoveragePolicies_ActiveClientDefault",
                table: "CoveragePolicies",
                column: "ClientId",
                unique: true,
                filter: "\"IsActive\" AND \"PurposeId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CoveragePolicies_ActivePerPurpose",
                table: "CoveragePolicies",
                columns: new[] { "ClientId", "PurposeId" },
                unique: true,
                filter: "\"IsActive\" AND \"PurposeId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalPackageInclusions_ClientId_PackageId_SortOrder",
                table: "MedicalPackageInclusions",
                columns: new[] { "ClientId", "PackageId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalPackages_ClientId_Code",
                table: "MedicalPackages",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalPackages_ClientId_PurposeId",
                table: "MedicalPackages",
                columns: new[] { "ClientId", "PurposeId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalPackageServiceTypes_ClientId_PackageId_ServiceTypeId",
                table: "MedicalPackageServiceTypes",
                columns: new[] { "ClientId", "PackageId", "ServiceTypeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalPackageServiceTypes_ClientId_ServiceTypeId",
                table: "MedicalPackageServiceTypes",
                columns: new[] { "ClientId", "ServiceTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestServices_ClientId_MedicalRequestId_ServiceTyp~",
                table: "MedicalRequestServices",
                columns: new[] { "ClientId", "MedicalRequestId", "ServiceTypeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestServices_ClientId_ServiceTypeId",
                table: "MedicalRequestServices",
                columns: new[] { "ClientId", "ServiceTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalServiceTypes_ClientId_Code",
                table: "MedicalServiceTypes",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRequests_MedicalPackages_ClientId_PackageId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "PackageId" },
                principalTable: "MedicalPackages",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            // Hand-written: the standard rows for existing clients (see StandardServiceCoverageSql).
            migrationBuilder.Sql(StandardServiceCoverageSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRequests_MedicalPackages_ClientId_PackageId",
                table: "MedicalRequests");

            migrationBuilder.DropTable(
                name: "CoveragePolicies");

            migrationBuilder.DropTable(
                name: "MedicalPackageInclusions");

            migrationBuilder.DropTable(
                name: "MedicalPackageServiceTypes");

            migrationBuilder.DropTable(
                name: "MedicalRequestServices");

            migrationBuilder.DropTable(
                name: "MedicalPackages");

            migrationBuilder.DropTable(
                name: "MedicalServiceTypes");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_MedicalRequests_ClientId_Id",
                table: "MedicalRequests");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_PackageId",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_CompanySharePercent",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_CoverageOverriddenFromPolicy",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CompanySharePercent",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CoverageOverriddenFromPolicy",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CoverageType",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "PackageId",
                table: "MedicalRequests");
        }
    }
}
