using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequestDetail : Migration
    {
        /// <summary>
        /// Submission now waits for approval (medical-request-detail.md, decision 1): every stored <c>Requested</c>
        /// becomes <c>PendingApproval</c>, on the requests and in their status history. The history is append-only, so
        /// its trigger is switched off for this one statement and on again in the same transaction. Running it twice
        /// changes nothing.
        /// </summary>
        private const string RenameRequestedSql = """
            UPDATE "MedicalRequests" SET "Stage" = 'PendingApproval' WHERE "Stage" = 'Requested';

            ALTER TABLE "MedicalRequestStatusHistory" DISABLE TRIGGER "TR_MedicalRequestStatusHistory_AppendOnly";
            UPDATE "MedicalRequestStatusHistory" SET "FromStatus" = 'PendingApproval' WHERE "FromStatus" = 'Requested';
            UPDATE "MedicalRequestStatusHistory" SET "ToStatus" = 'PendingApproval' WHERE "ToStatus" = 'Requested';
            ALTER TABLE "MedicalRequestStatusHistory" ENABLE TRIGGER "TR_MedicalRequestStatusHistory_AppendOnly";
            """;

        /// <summary>
        /// The 2026 Philippine regular holidays (decision 2) for every existing client on Manila time; the demo seeder
        /// adds the same rows to new demo clients. Other clients get none (Monday to Friday only) until they add their
        /// own. Rows a client already has for a date are kept.
        /// </summary>
        private const string SeedHolidaysSql = """
            INSERT INTO "ClientHolidays" ("ClientId", "Date", "Name", "CreatedAt")
            SELECT c."Id", h.date, h.name, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                (DATE '2026-01-01', 'New Year''s Day'),
                (DATE '2026-04-02', 'Maundy Thursday'),
                (DATE '2026-04-03', 'Good Friday'),
                (DATE '2026-04-09', 'Araw ng Kagitingan'),
                (DATE '2026-05-01', 'Labor Day'),
                (DATE '2026-06-12', 'Independence Day'),
                (DATE '2026-08-31', 'National Heroes Day'),
                (DATE '2026-11-30', 'Bonifacio Day'),
                (DATE '2026-12-25', 'Christmas Day'),
                (DATE '2026-12-30', 'Rizal Day')) AS h(date, name)
            WHERE c."TimeZoneId" = 'Asia/Manila'
            ON CONFLICT ("ClientId", "Date") DO NOTHING;
            """;

        /// <summary>
        /// Back to <c>Requested</c>. Refused once a request has been approved or rejected: the old status model has no
        /// place for those, and the append-only history must not be rewritten to hide them.
        /// </summary>
        private const string RenameBackSql = """
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM "MedicalRequestStatusHistory" WHERE "ToStatus" IN ('Approved', 'Rejected'))
                   OR EXISTS (SELECT 1 FROM "MedicalRequests" WHERE "Stage" IN ('Approved', 'Rejected')) THEN
                    RAISE EXCEPTION 'Requests have been approved or rejected: the RequestDetail migration cannot be reverted.';
                END IF;
            END
            $$;

            UPDATE "MedicalRequests" SET "Stage" = 'Requested' WHERE "Stage" = 'PendingApproval';

            ALTER TABLE "MedicalRequestStatusHistory" DISABLE TRIGGER "TR_MedicalRequestStatusHistory_AppendOnly";
            UPDATE "MedicalRequestStatusHistory" SET "FromStatus" = 'Requested' WHERE "FromStatus" = 'PendingApproval';
            UPDATE "MedicalRequestStatusHistory" SET "ToStatus" = 'Requested' WHERE "ToStatus" = 'PendingApproval';
            ALTER TABLE "MedicalRequestStatusHistory" ENABLE TRIGGER "TR_MedicalRequestStatusHistory_AppendOnly";
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SlaTargetWorkingDays",
                table: "MedicalRequestPurposes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClientHolidays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientHolidays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClientHolidays_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestPurposes_SlaTargetWorkingDays",
                table: "MedicalRequestPurposes",
                sql: "\"SlaTargetWorkingDays\" IS NULL OR \"SlaTargetWorkingDays\" BETWEEN 1 AND 60");

            migrationBuilder.CreateIndex(
                name: "IX_AccessLogs_ClientId_UserId_Event_OccurredAt",
                table: "AccessLogs",
                columns: new[] { "ClientId", "UserId", "Event", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ClientHolidays_ClientId_Date",
                table: "ClientHolidays",
                columns: new[] { "ClientId", "Date" },
                unique: true);

            migrationBuilder.Sql(RenameRequestedSql);
            migrationBuilder.Sql(SeedHolidaysSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RenameBackSql);

            migrationBuilder.DropTable(
                name: "ClientHolidays");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestPurposes_SlaTargetWorkingDays",
                table: "MedicalRequestPurposes");

            migrationBuilder.DropIndex(
                name: "IX_AccessLogs_ClientId_UserId_Event_OccurredAt",
                table: "AccessLogs");

            migrationBuilder.DropColumn(
                name: "SlaTargetWorkingDays",
                table: "MedicalRequestPurposes");
        }
    }
}
