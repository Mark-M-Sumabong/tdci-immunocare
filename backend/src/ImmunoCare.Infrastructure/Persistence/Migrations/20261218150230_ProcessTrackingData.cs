using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Process tracking's data for the clients and requests that exist now (medical-request-process-tracking.md, D1,
    /// change C2). Values are fixed here (not read from code) so this migration always does the same thing; a database
    /// test keeps them equal to <c>StandardProcessDefinition.Steps</c>, and clients created later get them from the
    /// start-up sync. Each statement only adds what is missing, so running it again changes nothing. No existing row
    /// changes, and no grant.
    /// </summary>
    public partial class ProcessTrackingData : Migration
    {
        /// <summary>D1: each client's default definition (no purpose) and its PEME one, version 1, flagged for business review.</summary>
        public const string DefinitionsSql = """
            INSERT INTO "ProcessDefinitions" ("ClientId", "PurposeId", "Version", "IsActive", "NeedsBusinessReview", "CreatedAt")
            SELECT c."Id", NULL, 1, TRUE, TRUE, now()
            FROM "Clients" c
            WHERE NOT EXISTS (SELECT 1 FROM "ProcessDefinitions" d WHERE d."ClientId" = c."Id" AND d."PurposeId" IS NULL);

            INSERT INTO "ProcessDefinitions" ("ClientId", "PurposeId", "Version", "IsActive", "NeedsBusinessReview", "CreatedAt")
            SELECT p."ClientId", p."Id", 1, TRUE, TRUE, now()
            FROM "MedicalRequestPurposes" p
            WHERE p."Code" = 'PEME'
              AND NOT EXISTS (SELECT 1 FROM "ProcessDefinitions" d WHERE d."ClientId" = p."ClientId" AND d."PurposeId" = p."Id");
            """;

        /// <summary>D1: the six standard steps, for the definitions this migration added (those without steps).</summary>
        public const string StepsSql = """
            INSERT INTO "ProcessDefinitionSteps"
                ("ClientId", "ProcessDefinitionId", "SortOrder", "Key", "Name", "ResponsibleRole", "TargetWorkingDays", "Description", "StartsWhen", "CreatedAt")
            SELECT d."ClientId", d."Id", v.sort_order, v.key, v.name, v.role, v.target, v.description, v.starts_when, now()
            FROM "ProcessDefinitions" d
            CROSS JOIN (VALUES
                (1, 'created', 'Request Created', 'HR – Planning & Deployment', 0.5,
                    'HR prepares and submits the request with the crew member''s details and documents.', 'When the request is drafted'),
                (2, 'approved', 'Approval', 'Medical Officer', 1.0,
                    'An approver reviews the request and its documents and approves it for scheduling.', 'After the request is submitted'),
                (3, 'clinic-scheduled', 'Clinic Scheduling', 'Clinic / Medical Provider', 1.0,
                    'The clinic confirms the appointment date, time and facility.', 'After approval'),
                (4, 'medical-examination', 'Medical Examination', 'Clinic / Medical Provider', 1.0,
                    'The crew member attends the clinic for the examination and tests.', 'At the scheduled clinic visit'),
                (5, 'results-clearance', 'Results & Clearance', 'Clinic / Medical Officer', 1.0,
                    'The clinic records the results and the medical officer reviews the clearance.', 'After the examination, when the clinic sends the results'),
                (6, 'fit-to-work', 'Fit-to-Work / Final', 'HR – Planning & Deployment', 0.5,
                    'HR finalizes the request and releases the fit-to-work result.', 'After the results are reviewed')
            ) AS v(sort_order, key, name, role, target, description, starts_when)
            WHERE NOT EXISTS (SELECT 1 FROM "ProcessDefinitionSteps" s WHERE s."ClientId" = d."ClientId" AND s."ProcessDefinitionId" = d."Id");
            """;

        /// <summary>
        /// C2: a snapshot for every submitted request without one, from its purpose's active definition or the client's
        /// default, marked as backfilled. The JSON has the shape <c>ProcessSnapshotJson</c> writes.
        /// </summary>
        public const string BackfillSnapshotsSql = """
            INSERT INTO "MedicalRequestProcessSnapshots"
                ("ClientId", "MedicalRequestId", "ProcessDefinitionId", "DefinitionVersion", "Steps", "Backfilled", "CreatedAt")
            SELECT r."ClientId", r."Id", d."Id", d."Version",
                   (SELECT jsonb_agg(jsonb_build_object(
                               'key', s."Key", 'name', s."Name", 'responsibleRole', s."ResponsibleRole",
                               'targetWorkingDays', s."TargetWorkingDays", 'description', s."Description", 'startsWhen', s."StartsWhen")
                           ORDER BY s."SortOrder")
                    FROM "ProcessDefinitionSteps" s
                    WHERE s."ClientId" = d."ClientId" AND s."ProcessDefinitionId" = d."Id"),
                   TRUE, now()
            FROM "MedicalRequests" r
            JOIN LATERAL (
                SELECT x."Id", x."ClientId", x."Version"
                FROM "ProcessDefinitions" x
                WHERE x."ClientId" = r."ClientId" AND x."IsActive" AND (x."PurposeId" = r."PurposeId" OR x."PurposeId" IS NULL)
                ORDER BY x."PurposeId" IS NULL
                LIMIT 1
            ) d ON TRUE
            WHERE r."Stage" <> 'Draft'
              AND NOT EXISTS (SELECT 1 FROM "MedicalRequestProcessSnapshots" q WHERE q."ClientId" = r."ClientId" AND q."MedicalRequestId" = r."Id");
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(DefinitionsSql);
            migrationBuilder.Sql(StepsSql);
            migrationBuilder.Sql(BackfillSnapshotsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only rows this migration adds, in its own new tables; the schema migration's Down drops them anyway.
            migrationBuilder.Sql("""
                DELETE FROM "MedicalRequestProcessSnapshots" WHERE "Backfilled";
                """);
        }
    }
}
