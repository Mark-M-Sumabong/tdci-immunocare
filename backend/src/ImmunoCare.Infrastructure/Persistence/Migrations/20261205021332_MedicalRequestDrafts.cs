using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MedicalRequestDrafts : Migration
    {
        /// <summary>The standard purposes and requesting units (as in StandardLookups on 2026-12-05) for every existing client.</summary>
        private const string StandardLookupsSql = """
            INSERT INTO "MedicalRequestPurposes" ("ClientId", "Code", "Name", "ReportingType", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.reporting_type, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('PEME', 'PEME (Pre-Employment Medical Examination)', 'Peme', 10),
                ('FIT-TO-WORK', 'Fit-to-Work Clearance', 'FitToWork', 20),
                ('PERIODIC', 'Periodic Medical Examination', 'Periodic', 30),
                ('VACCINATION', 'Vaccination / Immunization', 'Other', 40),
                ('DIAGNOSTIC', 'Diagnostic Tests', 'SpecialExam', 50),
                ('OTHER', 'Other Medical Service', 'Other', 90)
            ) AS v(code, name, reporting_type, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "MedicalRequestPurposes" p WHERE p."ClientId" = c."Id" AND p."Code" = v.code);

            INSERT INTO "RequestingUnits" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('HR-MANNING', 'HR – Manning & Deployment', 10),
                ('CREWING-OPS', 'Crewing Operations', 20),
                ('MEDICAL', 'Medical Department', 30),
                ('FLEET-PERSONNEL', 'Fleet Personnel', 40)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "RequestingUnits" u WHERE u."ClientId" = c."Id" AND u."Code" = v.code);
            """;

        /// <summary>
        /// Existing requests (all submitted): a medical service of standard priority, the purpose matching their
        /// dashboard category, raised by HR, due a week after the request (client's calendar), numbered in request
        /// order per client and year; then the counters continue from there.
        /// </summary>
        private const string BackfillRequestsSql = """
            UPDATE "MedicalRequests" r
            SET "RequestType" = 'MedicalService',
                "Priority" = 'Standard',
                "PurposeId" = p."Id",
                "RequestingUnitId" = u."Id",
                "TargetCompletionDate" = (r."RequestedAt" AT TIME ZONE c."TimeZoneId")::date + 7
            FROM "Clients" c, "MedicalRequestPurposes" p, "RequestingUnits" u
            WHERE c."Id" = r."ClientId"
              AND p."ClientId" = r."ClientId"
              AND p."Code" = CASE r."Type"
                  WHEN 'Peme' THEN 'PEME' WHEN 'FitToWork' THEN 'FIT-TO-WORK' WHEN 'Periodic' THEN 'PERIODIC'
                  WHEN 'SpecialExam' THEN 'DIAGNOSTIC' ELSE 'OTHER' END
              AND u."ClientId" = r."ClientId" AND u."Code" = 'HR-MANNING';

            WITH numbered AS (
                SELECT r."Id",
                       EXTRACT(YEAR FROM r."RequestedAt" AT TIME ZONE c."TimeZoneId")::int AS year,
                       row_number() OVER (
                           PARTITION BY r."ClientId", EXTRACT(YEAR FROM r."RequestedAt" AT TIME ZONE c."TimeZoneId")
                           ORDER BY r."RequestedAt", r."Id") AS sequence
                FROM "MedicalRequests" r JOIN "Clients" c ON c."Id" = r."ClientId")
            UPDATE "MedicalRequests" r
            SET "RequestNumber" = 'MR-' || lpad(n.year::text, 4, '0') || '-' || lpad(n.sequence::text, 6, '0')
            FROM numbered n
            WHERE n."Id" = r."Id";

            INSERT INTO "RequestNumberCounters" ("ClientId", "Year", "LastNumber", "CreatedAt")
            SELECT "ClientId", substring("RequestNumber" FROM 4 FOR 4)::int, max(substring("RequestNumber" FROM 9)::bigint), now()
            FROM "MedicalRequests"
            GROUP BY "ClientId", substring("RequestNumber" FROM 4 FOR 4);

            ALTER TABLE "MedicalRequests"
                ALTER COLUMN "RequestType" DROP DEFAULT,
                ALTER COLUMN "Priority" DROP DEFAULT,
                ALTER COLUMN "PurposeId" DROP DEFAULT,
                ALTER COLUMN "RequestingUnitId" DROP DEFAULT,
                ALTER COLUMN "RequestNumber" DROP DEFAULT,
                ALTER COLUMN "TargetCompletionDate" DROP DEFAULT;
            """;


        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_CrewMemberId",
                table: "MedicalRequests");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "RequestedAt",
                table: "MedicalRequests",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<int>(
                name: "DeploymentId",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                table: "MedicalRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "PurposeId",
                table: "MedicalRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Remarks",
                table: "MedicalRequests",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestNumber",
                table: "MedicalRequests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "RequestType",
                table: "MedicalRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "RequestTypeOtherText",
                table: "MedicalRequests",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequestingUnitId",
                table: "MedicalRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "TargetCompletionDate",
                table: "MedicalRequests",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "MedicalRequests",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "MedicalRequestPurposes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ReportingType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestPurposes", x => x.Id);
                    table.UniqueConstraint("AK_MedicalRequestPurposes_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_MedicalRequestPurposes_Code", "\"Code\" ~ '^[A-Z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_MedicalRequestPurposes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequestingUnits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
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
                    table.PrimaryKey("PK_RequestingUnits", x => x.Id);
                    table.UniqueConstraint("AK_RequestingUnits_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_RequestingUnits_Code", "\"Code\" ~ '^[A-Z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_RequestingUnits_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequestNumberCounters",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    LastNumber = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestNumberCounters", x => x.Id);
                    table.CheckConstraint("CK_RequestNumberCounters_LastNumber", "\"LastNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_RequestNumberCounters_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Vessels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ImoNumber = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vessels", x => x.Id);
                    table.UniqueConstraint("AK_Vessels_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_Vessels_ImoNumber", "\"ImoNumber\" IS NULL OR \"ImoNumber\" ~ '^[0-9]{7}$'");
                    table.ForeignKey(
                        name: "FK_Vessels_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrewDeployments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    VesselId = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    JoiningDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewDeployments", x => x.Id);
                    table.UniqueConstraint("AK_CrewDeployments_ClientId_CrewMemberId_Id", x => new { x.ClientId, x.CrewMemberId, x.Id });
                    table.ForeignKey(
                        name: "FK_CrewDeployments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewDeployments_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewDeployments_Vessels_ClientId_VesselId",
                        columns: x => new { x.ClientId, x.VesselId },
                        principalTable: "Vessels",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            // Hand-written: fill in what requests made before drafts existed need, before the keys and checks
            // below are added. Changes only the new columns; the values are fixed here (not read from code) so
            // this migration always does the same thing. Standard lookups for clients created later come from
            // StandardLookupSync.
            migrationBuilder.Sql(StandardLookupsSql);
            migrationBuilder.Sql(BackfillRequestsSql);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_CreatedBy_Stage",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "CreatedBy", "Stage" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_CrewMemberId_DeploymentId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "CrewMemberId", "DeploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_PurposeId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "PurposeId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_RequestingUnitId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "RequestingUnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_RequestNumber",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "RequestNumber" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_RequestedAt",
                table: "MedicalRequests",
                sql: "(\"Stage\" = 'Draft') = (\"RequestedAt\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_RequestNumber",
                table: "MedicalRequests",
                sql: "\"RequestNumber\" ~ '^MR-[0-9]{4}-[0-9]{6,12}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_RequestTypeOtherText",
                table: "MedicalRequests",
                sql: "(\"RequestType\" = 'Other') = (\"RequestTypeOtherText\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CrewDeployments_ClientId_CrewMemberId_Status",
                table: "CrewDeployments",
                columns: new[] { "ClientId", "CrewMemberId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewDeployments_ClientId_VesselId",
                table: "CrewDeployments",
                columns: new[] { "ClientId", "VesselId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestPurposes_ClientId_Code",
                table: "MedicalRequestPurposes",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RequestingUnits_ClientId_Code",
                table: "RequestingUnits",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RequestNumberCounters_ClientId_Year",
                table: "RequestNumberCounters",
                columns: new[] { "ClientId", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Vessels_ClientId_ImoNumber",
                table: "Vessels",
                columns: new[] { "ClientId", "ImoNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRequests_CrewDeployments_ClientId_CrewMemberId_Deplo~",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "CrewMemberId", "DeploymentId" },
                principalTable: "CrewDeployments",
                principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRequests_MedicalRequestPurposes_ClientId_PurposeId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "PurposeId" },
                principalTable: "MedicalRequestPurposes",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRequests_RequestingUnits_ClientId_RequestingUnitId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "RequestingUnitId" },
                principalTable: "RequestingUnits",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRequests_CrewDeployments_ClientId_CrewMemberId_Deplo~",
                table: "MedicalRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRequests_MedicalRequestPurposes_ClientId_PurposeId",
                table: "MedicalRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRequests_RequestingUnits_ClientId_RequestingUnitId",
                table: "MedicalRequests");

            migrationBuilder.DropTable(
                name: "CrewDeployments");

            migrationBuilder.DropTable(
                name: "MedicalRequestPurposes");

            migrationBuilder.DropTable(
                name: "RequestingUnits");

            migrationBuilder.DropTable(
                name: "RequestNumberCounters");

            migrationBuilder.DropTable(
                name: "Vessels");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_CreatedBy_Stage",
                table: "MedicalRequests");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_CrewMemberId_DeploymentId",
                table: "MedicalRequests");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_PurposeId",
                table: "MedicalRequests");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_RequestingUnitId",
                table: "MedicalRequests");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_RequestNumber",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_RequestedAt",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_RequestNumber",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_RequestTypeOtherText",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "DeploymentId",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "PurposeId",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "Remarks",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "RequestNumber",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "RequestType",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "RequestTypeOtherText",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "RequestingUnitId",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "TargetCompletionDate",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "MedicalRequests");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "RequestedAt",
                table: "MedicalRequests",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_CrewMemberId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "CrewMemberId" });
        }
    }
}
