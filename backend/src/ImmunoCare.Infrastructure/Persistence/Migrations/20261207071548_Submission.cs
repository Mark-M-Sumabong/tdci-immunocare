using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Submission : Migration
    {
        /// <summary>
        /// Existing requests past Draft (demo data; nothing was submitted through Step 5 before this migration) get
        /// their final numbers (section 14.4): in request order per client and year of the request (client's time zone),
        /// as the draft numbers were. Then the IMC-REQ counters continue from there.
        /// </summary>
        private const string BackfillSubmissionNumbersSql = """
            WITH numbered AS (
                SELECT r."Id",
                       EXTRACT(YEAR FROM r."RequestedAt" AT TIME ZONE c."TimeZoneId")::int AS year,
                       row_number() OVER (
                           PARTITION BY r."ClientId", EXTRACT(YEAR FROM r."RequestedAt" AT TIME ZONE c."TimeZoneId")
                           ORDER BY r."RequestedAt", r."Id") AS sequence
                FROM "MedicalRequests" r JOIN "Clients" c ON c."Id" = r."ClientId"
                WHERE r."Stage" <> 'Draft' AND r."SubmissionNumber" IS NULL)
            UPDATE "MedicalRequests" r
            SET "SubmissionNumber" = 'IMC-REQ-' || lpad(n.year::text, 4, '0') || '-' || lpad(n.sequence::text, 6, '0')
            FROM numbered n
            WHERE n."Id" = r."Id";

            INSERT INTO "RequestNumberCounters" ("ClientId", "Series", "Year", "LastNumber", "CreatedAt")
            SELECT "ClientId", 'IMC-REQ', substring("SubmissionNumber" FROM 9 FOR 4)::int, max(substring("SubmissionNumber" FROM 14)::bigint), now()
            FROM "MedicalRequests"
            WHERE "SubmissionNumber" IS NOT NULL
            GROUP BY "ClientId", substring("SubmissionNumber" FROM 9 FOR 4);
            """;

        /// <summary>The status history is append-only, like the log tables (the same function, from AuditLogging).</summary>
        private const string AppendOnlyHistorySql = """
            CREATE TRIGGER "TR_MedicalRequestStatusHistory_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestStatusHistory"
                FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RequestNumberCounters_ClientId_Year",
                table: "RequestNumberCounters");

            migrationBuilder.AddColumn<string>(
                name: "Series",
                table: "RequestNumberCounters",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "MR");

            migrationBuilder.AddColumn<string>(
                name: "ReadinessSnapshot",
                table: "MedicalRequests",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SubmissionAttested",
                table: "MedicalRequests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "SubmissionIdempotencyKey",
                table: "MedicalRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubmissionNumber",
                table: "MedicalRequests",
                type: "character varying(25)",
                maxLength: 25,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubmittedBy",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MedicalRequestStatusHistory",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    FromStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ToStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ChangedBy = table.Column<int>(type: "integer", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestStatusHistory", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestStatusHistory_Change", "\"FromStatus\" IS NULL OR \"FromStatus\" <> \"ToStatus\"");
                    table.ForeignKey(
                        name: "FK_MedicalRequestStatusHistory_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestStatusHistory_MedicalRequests_ClientId_Medica~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PayloadVersion = table.Column<int>(type: "integer", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.Id);
                    table.CheckConstraint("CK_OutboxMessages_Attempts", "\"Attempts\" >= 0");
                    table.CheckConstraint("CK_OutboxMessages_PayloadVersion", "\"PayloadVersion\" >= 1");
                    table.ForeignKey(
                        name: "FK_OutboxMessages_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequestNumberCounters_ClientId_Series_Year",
                table: "RequestNumberCounters",
                columns: new[] { "ClientId", "Series", "Year" },
                unique: true);

            // Before the checks below, which need every request past Draft to have its final number.
            migrationBuilder.Sql(BackfillSubmissionNumbersSql);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ')");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_SubmissionNumber",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "SubmissionNumber" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_Submission",
                table: "MedicalRequests",
                sql: "(\"SubmittedBy\" IS NULL) = (\"SubmissionIdempotencyKey\" IS NULL) AND (\"SubmittedBy\" IS NULL) = (\"ReadinessSnapshot\" IS NULL) AND (\"SubmittedBy\" IS NULL OR (\"SubmissionAttested\" AND \"Stage\" <> 'Draft')) AND (\"SubmittedBy\" IS NOT NULL OR NOT \"SubmissionAttested\")");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_SubmissionNumber",
                table: "MedicalRequests",
                sql: "(\"Stage\" = 'Draft') = (\"SubmissionNumber\" IS NULL) AND (\"SubmissionNumber\" IS NULL OR \"SubmissionNumber\" ~ '^IMC-REQ-[0-9]{4}-[0-9]{6,12}$')");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestStatusHistory_ClientId_MedicalRequestId_Chang~",
                table: "MedicalRequestStatusHistory",
                columns: new[] { "ClientId", "MedicalRequestId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_ClientId",
                table: "OutboxMessages",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Pending",
                table: "OutboxMessages",
                column: "OccurredAt",
                filter: "\"ProcessedAt\" IS NULL");

            migrationBuilder.Sql(AppendOnlyHistorySql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the table drops its trigger. The IMC-REQ counters go before the (ClientId, Year) index returns.
            migrationBuilder.Sql("""DELETE FROM "RequestNumberCounters" WHERE "Series" <> 'MR';""");

            migrationBuilder.DropTable(
                name: "MedicalRequestStatusHistory");

            migrationBuilder.DropTable(
                name: "OutboxMessages");

            migrationBuilder.DropIndex(
                name: "IX_RequestNumberCounters_ClientId_Series_Year",
                table: "RequestNumberCounters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_SubmissionNumber",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_Submission",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_SubmissionNumber",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropColumn(
                name: "ReadinessSnapshot",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "SubmissionAttested",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "SubmissionIdempotencyKey",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "SubmissionNumber",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "SubmittedBy",
                table: "MedicalRequests");

            migrationBuilder.CreateIndex(
                name: "IX_RequestNumberCounters_ClientId_Year",
                table: "RequestNumberCounters",
                columns: new[] { "ClientId", "Year" },
                unique: true);
        }
    }
}
