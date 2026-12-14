using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cancel and Edit's data for the clients that exist now (medical-request-actions.md). Values are fixed here (not
    /// read from code) so this migration always does the same thing; clients created later get them from the start-up
    /// sync. Each statement adds only what is missing, so running it again changes nothing. No request is changed.
    /// </summary>
    public partial class RequestActionsData : Migration
    {
        /// <summary>C3: why a request is cancelled (TODO(product-review): marked for review).</summary>
        private const string CancelReasonsSql = """
            INSERT INTO "CancelReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('crew-unavailable', 'Crew member unavailable', 10),
                ('deployment-changed', 'Deployment changed', 20),
                ('duplicate-request', 'Duplicate request', 30),
                ('no-longer-required', 'No longer required', 40),
                ('other', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "CancelReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = v.code);
            """;

        /// <summary>E5: the edits' history is append-only, like the status history (the same function).</summary>
        private const string AppendOnlyDetailEditsSql = """
            DROP TRIGGER IF EXISTS "TR_MedicalRequestDetailEdits_AppendOnly" ON "MedicalRequestDetailEdits";
            CREATE TRIGGER "TR_MedicalRequestDetailEdits_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestDetailEdits"
                FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(CancelReasonsSql);
            migrationBuilder.Sql(AppendOnlyDetailEditsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only what this migration added; the tables themselves go with the schema migration.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_MedicalRequestDetailEdits_AppendOnly" ON "MedicalRequestDetailEdits";
                DELETE FROM "CancelReasons";
                """);
        }
    }
}
