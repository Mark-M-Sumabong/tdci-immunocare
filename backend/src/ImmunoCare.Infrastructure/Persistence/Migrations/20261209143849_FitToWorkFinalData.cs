using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Fit-to-Work / Final stage's data for the clients that exist now (medical-request-detail.md, section 13).
    /// Values are fixed here (not read from code) so this migration always does the same thing; clients created later
    /// get them from the start-up syncs. Each statement adds only what is missing, so running it again changes nothing.
    /// No request, status, grant, attachment or existing document type is changed, and no request is finalized: the
    /// Completed requests that exist keep their page (F10).
    /// </summary>
    public partial class FitToWorkFinalData : Migration
    {
        /// <summary>
        /// F4: the Fit-to-Work Assessment, sensitivity Clearance (TODO(product-review): marked for review). A client that
        /// already has a type with this code keeps its own row as it is.
        /// </summary>
        private const string AssessmentTypeSql = """
            INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "Sensitivity", "CreatedAt")
            SELECT c."Id", 'FIT_TO_WORK_ASSESSMENT', 'Fit-to-Work Assessment', 66, TRUE, 'Clearance', now()
            FROM "Clients" c
            WHERE NOT EXISTS (SELECT 1 FROM "DocumentTypes" t WHERE t."ClientId" = c."Id" AND t."Code" = 'FIT_TO_WORK_ASSESSMENT');
            """;

        /// <summary>F9: why a crew member who isn't cleared leaves the process (TODO(product-review): marked for review).</summary>
        private const string DispositionReasonsSql = """
            INSERT INTO "DispositionReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('replacement-requested', 'Replacement requested', 10),
                ('reassigned', 'Reassigned to another role', 20),
                ('contract-withdrawn', 'Contract withdrawn', 30),
                ('other', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "DispositionReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = v.code);
            """;

        /// <summary>
        /// F4: the PEME purpose's required final documents, the certificate only when cleared and the assessment for
        /// every outcome (TODO(product-review): marked for review). Only for a client with no requirement rows yet, in
        /// one statement so both rows go in together.
        /// </summary>
        private const string FinalRequirementsSql = """
            INSERT INTO "FinalDocumentRequirements" ("ClientId", "PurposeId", "PackageId", "DocumentTypeId", "ClearedOnly", "IsActive", "CreatedAt")
            SELECT p."ClientId", p."Id", NULL, t."Id", v.cleared_only, TRUE, now()
            FROM "MedicalRequestPurposes" p
            CROSS JOIN (VALUES
                ('MEDICAL_CLEARANCE_CERTIFICATE', TRUE),
                ('FIT_TO_WORK_ASSESSMENT', FALSE)
            ) AS v(type_code, cleared_only)
            JOIN "DocumentTypes" t ON t."ClientId" = p."ClientId" AND t."Code" = v.type_code
            WHERE p."Code" = 'PEME'
              AND NOT EXISTS (SELECT 1 FROM "FinalDocumentRequirements" r WHERE r."ClientId" = p."ClientId");
            """;

        /// <summary>F6: the receiving team (TODO(product-review): marked for review). A team already set is kept.</summary>
        private const string ReceivingTeamSql = """
            UPDATE "Clients" SET "ReceivingTeamName" = 'Planning & Deployment' WHERE "ReceivingTeamName" IS NULL;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(AssessmentTypeSql);
            migrationBuilder.Sql(DispositionReasonsSql);
            migrationBuilder.Sql(FinalRequirementsSql);
            migrationBuilder.Sql(ReceivingTeamSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only what this migration added and nothing refers to. The new tables and column go with the schema migration.
            migrationBuilder.Sql("""
                DELETE FROM "FinalDocumentRequirements";
                DELETE FROM "DispositionReasons";
                DELETE FROM "DocumentTypes" t
                WHERE t."Code" = 'FIT_TO_WORK_ASSESSMENT'
                  AND t."Sensitivity" = 'Clearance'
                  AND NOT EXISTS (SELECT 1 FROM "MedicalRequestAttachments" a WHERE a."DocumentTypeId" = t."Id")
                  AND NOT EXISTS (SELECT 1 FROM "PackageRequiredDocumentTypes" r WHERE r."DocumentTypeId" = t."Id");
                """);
        }
    }
}
