using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The SLA tab's settings for the clients that exist now (medical-request-sla-tab.md, S12, change C7), flagged for
    /// business review. Values are fixed here (not read from code) so this migration always does the same thing; a
    /// database test keeps them equal to <c>SlaPerformanceSettings.Default</c>, and clients created later get them from
    /// the start-up sync. Only adds what is missing, so running it again changes nothing.
    /// <para>
    /// The outcome rows of requests that already ended (C2) are not written here: they need the SLA calculation and the
    /// working calendar, so the start-up backfill writes them with the same code as the actions.
    /// </para>
    /// </summary>
    public partial class SlaPerformanceData : Migration
    {
        public const string SettingsSql = """
            INSERT INTO "ClientSlaSettings" ("ClientId", "RiskSlackDays", "MedianMinimumSamples", "MinimumSampleSize", "NeedsBusinessReview", "CreatedAt")
            SELECT c."Id", 1.0, 10, 5, TRUE, now()
            FROM "Clients" c
            WHERE NOT EXISTS (SELECT 1 FROM "ClientSlaSettings" s WHERE s."ClientId" = c."Id");
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SettingsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only rows in this feature's own new table; the schema migration's Down drops it anyway.
            migrationBuilder.Sql("""
                DELETE FROM "ClientSlaSettings" WHERE "NeedsBusinessReview";
                """);
        }
    }
}
