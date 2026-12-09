using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Results &amp; Clearance stage's data for the clients that exist now (medical-request-detail.md, section 12).
    /// Values are fixed here (not read from code) so this migration always does the same thing; clients created later
    /// get them from the start-up syncs. Each statement adds only what is missing, so running it again changes nothing.
    /// No request, status, grant, attachment or existing document type is changed, and no results are backfilled (R11).
    /// </summary>
    public partial class ResultsClearanceData : Migration
    {
        /// <summary>R4: the result codes per procedure kind (TODO(product-review): marked for review by the medical officer).</summary>
        private const string ResultCodesSql = """
            INSERT INTO "ResultCodes" ("ClientId", "Kind", "Code", "Name", "SuggestedStatus", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.kind, v.code, v.name, v.status, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('Examination', 'normal', 'Normal', 'Cleared', 10),
                ('Examination', 'abnormal', 'Abnormal', 'Flagged', 20),
                ('Imaging', 'normal', 'Normal', 'Cleared', 10),
                ('Imaging', 'abnormal', 'Abnormal', 'Flagged', 20),
                ('Diagnostic', 'normal', 'Normal', 'Cleared', 10),
                ('Diagnostic', 'abnormal', 'Abnormal', 'Flagged', 20),
                ('Laboratory', 'within-normal', 'Within Normal Limits', 'Cleared', 10),
                ('Laboratory', 'abnormal', 'Abnormal', 'Flagged', 20),
                ('DrugTest', 'negative', 'Negative', 'Cleared', 10),
                ('DrugTest', 'positive', 'Positive', 'Flagged', 20)
            ) AS v(kind, code, name, status, sort_order)
            WHERE NOT EXISTS (
                SELECT 1 FROM "ResultCodes" r WHERE r."ClientId" = c."Id" AND r."Kind" = v.kind AND r."Code" = v.code);
            """;

        /// <summary>R7: why results are corrected (TODO(product-review): marked for review).</summary>
        private const string CorrectionReasonsSql = """
            INSERT INTO "ResultCorrectionReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('entry-error', 'Entry error', 10),
                ('clinic-amended-report', 'Clinic amended the report', 20),
                ('other', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "ResultCorrectionReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = v.code);
            """;

        /// <summary>R5: each client's default validity rule, 12 months and at most 24 (TODO(product-review): marked for review).</summary>
        private const string ValidityRuleSql = """
            INSERT INTO "ClearanceValidityRules" ("ClientId", "PurposeId", "DefaultMonths", "MaxMonths", "IsActive", "CreatedAt")
            SELECT c."Id", NULL, 12, 24, TRUE, now()
            FROM "Clients" c
            WHERE NOT EXISTS (SELECT 1 FROM "ClearanceValidityRules" r WHERE r."ClientId" = c."Id" AND r."PurposeId" IS NULL);
            """;

        /// <summary>
        /// R3, R12: the clearance certificate, sensitivity Clearance (TODO(product-review): marked for review). A client
        /// that already has a type with this code keeps its own row as it is.
        /// </summary>
        private const string CertificateTypeSql = """
            INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "Sensitivity", "CreatedAt")
            SELECT c."Id", 'MEDICAL_CLEARANCE_CERTIFICATE', 'Medical Clearance Certificate', 65, TRUE, 'Clearance', now()
            FROM "Clients" c
            WHERE NOT EXISTS (SELECT 1 FROM "DocumentTypes" t WHERE t."ClientId" = c."Id" AND t."Code" = 'MEDICAL_CLEARANCE_CERTIFICATE');
            """;

        /// <summary>R7: the results' history is append-only, like the status history (the same function).</summary>
        private const string AppendOnlyResultChangesSql = """
            DROP TRIGGER IF EXISTS "TR_MedicalRequestResultChanges_AppendOnly" ON "MedicalRequestResultChanges";
            CREATE TRIGGER "TR_MedicalRequestResultChanges_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestResultChanges"
                FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(ResultCodesSql);
            migrationBuilder.Sql(CorrectionReasonsSql);
            migrationBuilder.Sql(ValidityRuleSql);
            migrationBuilder.Sql(CertificateTypeSql);
            migrationBuilder.Sql(AppendOnlyResultChangesSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only what this migration added and nothing refers to. The lookups' tables go with the schema migration.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_MedicalRequestResultChanges_AppendOnly" ON "MedicalRequestResultChanges";
                DELETE FROM "DocumentTypes" t
                WHERE t."Code" = 'MEDICAL_CLEARANCE_CERTIFICATE'
                  AND t."Sensitivity" = 'Clearance'
                  AND NOT EXISTS (SELECT 1 FROM "MedicalRequestAttachments" a WHERE a."DocumentTypeId" = t."Id")
                  AND NOT EXISTS (SELECT 1 FROM "PackageRequiredDocumentTypes" r WHERE r."DocumentTypeId" = t."Id");
                DELETE FROM "ClearanceValidityRules";
                DELETE FROM "ResultCorrectionReasons";
                DELETE FROM "ResultCodes";
                """);
        }
    }
}
