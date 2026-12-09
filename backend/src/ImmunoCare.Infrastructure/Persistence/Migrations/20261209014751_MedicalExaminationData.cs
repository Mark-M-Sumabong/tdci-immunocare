using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Medical Examination stage's data for the clients that exist now (medical-request-detail.md, section 11).
    /// Values are fixed here (not read from code) so this migration always does the same thing; clients created later
    /// get them from the start-up syncs. Each statement adds only what is missing, so running it again changes nothing.
    /// No request, status, grant, attachment or existing document type is changed: every existing type stays Standard
    /// (M6).
    /// </summary>
    public partial class MedicalExaminationData : Migration
    {
        /// <summary>M4: the waive reasons (TODO(product-review): marked for review by the medical officer).</summary>
        private const string WaiveReasonsSql = """
            INSERT INTO "WaiveReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('clinic-unable', 'Clinic unable to perform', 10),
                ('crew-declined', 'Crew member declined', 20),
                ('valid-recent-result', 'Valid recent result on file', 30),
                ('not-indicated', 'Not medically indicated', 40),
                ('other', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "WaiveReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = v.code);
            """;

        /// <summary>M10: a missed appointment is a reason to reschedule (TODO(product-review): marked for review).</summary>
        private const string CrewNoShowSql = """
            INSERT INTO "RescheduleReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", 'crew-no-show', 'Crew member did not attend', 40, TRUE, now()
            FROM "Clients" c
            WHERE NOT EXISTS (SELECT 1 FROM "RescheduleReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = 'crew-no-show');
            """;

        /// <summary>
        /// M5, M6: the clinic's reports, all Clinical (TODO(product-review): marked for review). A client that already
        /// has a type with one of these codes keeps its own row as it is.
        /// </summary>
        private const string ClinicalDocumentTypesSql = """
            INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "Sensitivity", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, 'Clinical', now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('MEDICAL_EXAM_REPORT', 'Medical Examination Report', 60),
                ('LABORATORY_RESULTS', 'Laboratory Results', 61),
                ('RADIOLOGY_REPORT', 'Radiology Report', 62),
                ('ECG_REPORT', 'ECG Report', 63),
                ('DRUG_TEST_RESULT', 'Drug Test Result', 64)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "DocumentTypes" t WHERE t."ClientId" = c."Id" AND t."Code" = v.code);
            """;

        /// <summary>M4: the procedure progress history is append-only, like the status history (the same function).</summary>
        private const string AppendOnlyProcedureChangesSql = """
            DROP TRIGGER IF EXISTS "TR_MedicalRequestProcedureChanges_AppendOnly" ON "MedicalRequestProcedureChanges";
            CREATE TRIGGER "TR_MedicalRequestProcedureChanges_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestProcedureChanges"
                FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(WaiveReasonsSql);
            migrationBuilder.Sql(CrewNoShowSql);
            migrationBuilder.Sql(ClinicalDocumentTypesSql);
            migrationBuilder.Sql(AppendOnlyProcedureChangesSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only what this migration added and nothing refers to.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_MedicalRequestProcedureChanges_AppendOnly" ON "MedicalRequestProcedureChanges";
                DELETE FROM "DocumentTypes" t
                WHERE t."Code" IN ('MEDICAL_EXAM_REPORT', 'LABORATORY_RESULTS', 'RADIOLOGY_REPORT', 'ECG_REPORT', 'DRUG_TEST_RESULT')
                  AND t."Sensitivity" = 'Clinical'
                  AND NOT EXISTS (SELECT 1 FROM "MedicalRequestAttachments" a WHERE a."DocumentTypeId" = t."Id")
                  AND NOT EXISTS (SELECT 1 FROM "PackageRequiredDocumentTypes" r WHERE r."DocumentTypeId" = t."Id");
                DELETE FROM "RescheduleReasons" r
                WHERE r."Code" = 'crew-no-show'
                  AND NOT EXISTS (SELECT 1 FROM "MedicalRequestScheduleChanges" c WHERE c."ClientId" = r."ClientId" AND c."ReasonCode" = 'crew-no-show');
                DELETE FROM "WaiveReasons" w
                WHERE NOT EXISTS (SELECT 1 FROM "MedicalRequestProcedures" p WHERE p."ClientId" = w."ClientId" AND p."WaiveReasonCode" = w."Code");
                """);
        }
    }
}
