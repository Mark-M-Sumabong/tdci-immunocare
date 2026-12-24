using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EscalationChangeRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EscalationEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ChangeRequestId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecipientKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    RecipientRoleCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    RecipientUserId = table.Column<int>(type: "integer", nullable: true),
                    CcRoleCodes = table.Column<string[]>(type: "text[]", nullable: true),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ActedBy = table.Column<int>(type: "integer", nullable: false),
                    ActedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EscalationEvents", x => x.Id);
                    table.CheckConstraint("CK_EscalationEvents_Assignment", "CASE WHEN \"Kind\" IN ('Opened', 'EscalatedFurther') THEN \"RecipientKind\" IS NOT NULL AND \"CcRoleCodes\" IS NOT NULL AND \"DueAt\" IS NOT NULL AND (\"RecipientRoleCode\" IS NULL) <> (\"RecipientUserId\" IS NULL) ELSE \"RecipientKind\" IS NULL AND \"RecipientRoleCode\" IS NULL AND \"RecipientUserId\" IS NULL AND \"CcRoleCodes\" IS NULL AND \"DueAt\" IS NULL END");
                    table.CheckConstraint("CK_EscalationEvents_Level", "\"Level\" > 0");
                    table.CheckConstraint("CK_EscalationEvents_Text", "\"Kind\" NOT IN ('NoteAdded', 'Resolved') OR length(btrim(\"Text\")) > 0 AND \"Text\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_EscalationEvents_ChangeRequests_ClientId_ChangeRequestId",
                        columns: x => new { x.ClientId, x.ChangeRequestId },
                        principalTable: "ChangeRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EscalationEvents_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EscalationEvents_MedicalRequests_ClientId_MedicalRequestId",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EscalationEvents_Users_ClientId_ActedBy",
                        columns: x => new { x.ClientId, x.ActedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EscalationLevels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    RecipientKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RecipientRoleCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    RecipientUserId = table.Column<int>(type: "integer", nullable: true),
                    CcRoleCodes = table.Column<string[]>(type: "text[]", nullable: false),
                    ResponseWorkingHours = table.Column<int>(type: "integer", nullable: false),
                    SendsOutboxEvent = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    NeedsBusinessReview = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EscalationLevels", x => x.Id);
                    table.CheckConstraint("CK_EscalationLevels_Level", "\"Level\" > 0");
                    table.CheckConstraint("CK_EscalationLevels_Recipient", "\"RecipientKind\" IN ('Role', 'User') AND (\"RecipientKind\" = 'Role') = (\"RecipientRoleCode\" IS NOT NULL) AND (\"RecipientKind\" = 'User') = (\"RecipientUserId\" IS NOT NULL)");
                    table.CheckConstraint("CK_EscalationLevels_Response", "\"ResponseWorkingHours\" > 0");
                    table.ForeignKey(
                        name: "FK_EscalationLevels_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EscalationEvents_ClientId_ActedBy",
                table: "EscalationEvents",
                columns: new[] { "ClientId", "ActedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_EscalationEvents_ClientId_ChangeRequestId_ActedAt",
                table: "EscalationEvents",
                columns: new[] { "ClientId", "ChangeRequestId", "ActedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EscalationEvents_ClientId_MedicalRequestId",
                table: "EscalationEvents",
                columns: new[] { "ClientId", "MedicalRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_EscalationEvents_IdempotencyKey",
                table: "EscalationEvents",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EscalationLevels_ClientId_Level",
                table: "EscalationLevels",
                columns: new[] { "ClientId", "Level" },
                unique: true);

            // Decision 11: escalation events are append-only, with the same trigger as the other log tables.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_EscalationEvents_AppendOnly" BEFORE UPDATE OR DELETE ON "EscalationEvents"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                """);

            // The journal keeps "escalation:{id}" for good. After a rollback and a new start, ids must not begin at 1 again:
            // the journal would take new events for ones it already has. Does nothing the first time.
            migrationBuilder.Sql("""
                DO $ids$
                BEGIN
                    PERFORM setval(pg_get_serial_sequence('"EscalationEvents"', 'Id'),
                        (SELECT max(substring("SourceKey" from 12)::int) FROM "MedicalRequestEvents" WHERE "SourceKey" LIKE 'escalation:%'));
                END
                $ids$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EscalationEvents");

            migrationBuilder.DropTable(
                name: "EscalationLevels");
        }
    }
}
