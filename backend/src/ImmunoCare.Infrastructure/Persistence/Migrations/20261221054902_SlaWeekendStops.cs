using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Open question 6 of medical-request-sla-tab.md (approved 2026-12-21): a stop on the days off right after the due
    /// day is Met, not Breached. Outcome rows judged under the old rule are removed, with their step rows, so the start-up
    /// backfill writes them again with the current calculation (the same code as the actions).
    /// <para>
    /// Only rows the rule change can affect are removed: Completed, Breached, and exactly the target in SLA days (a stop
    /// after the due day but before any further working time). A real breach of under 0.1 day also matches; it is
    /// written again unchanged. Rewritten rows are marked <c>Backfilled</c>. Running this again removes only rows that
    /// still match, which the backfill then writes again the same way.
    /// </para>
    /// </summary>
    public partial class SlaWeekendStops : Migration
    {
        public const string Affected = """
            o."Outcome" = 'Completed' AND o."SlaResult" = 'Breached' AND o."SlaDays" = o."TargetWorkingDays"
            """;

        public const string RemoveSql = $$"""
            DELETE FROM "MedicalRequestStepDurations" d
            USING "MedicalRequestSlaOutcomes" o
            WHERE d."ClientId" = o."ClientId" AND d."MedicalRequestId" = o."MedicalRequestId" AND {{Affected}};
            DELETE FROM "MedicalRequestSlaOutcomes" o WHERE {{Affected}};
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RemoveSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to restore: the removed rows held the old rule's result, and the backfill has written them again.
        }
    }
}
