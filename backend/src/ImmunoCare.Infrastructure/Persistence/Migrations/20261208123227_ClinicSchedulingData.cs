using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Clinic Scheduled stage's data for the clients that exist now (medical-request-detail.md, section 10.6).
    /// Values are fixed here (not read from code) so this migration always does the same thing; clients created later
    /// get them from the start-up syncs. Each statement adds or sets only what is missing, so running it again changes
    /// nothing. No request, status, grant or attachment is changed.
    /// </summary>
    public partial class ClinicSchedulingData : Migration
    {
        /// <summary>
        /// S4: the standard PEME package's inclusions get their kind by name. Only rows still at the column default
        /// (Examination) are set, so an administrator's later change is kept. A client's own inclusions stay
        /// Examination (TODO(product-review): marked for review).
        /// </summary>
        private const string InclusionKindsSql = """
            UPDATE "MedicalPackageInclusions" i
            SET "Kind" = v.kind
            FROM "MedicalPackages" p,
                 (VALUES
                    ('Laboratory Tests (CBC, Urinalysis, etc.)', 'Laboratory'),
                    ('Chest X-ray', 'Imaging'),
                    ('ECG', 'Diagnostic'),
                    ('Drug & Alcohol Test', 'DrugTest'),
                    ('Seafarer Medical Certificate (STCW / Flag State)', 'Deliverable'),
                    ('Digital Results to ImmunoCare', 'Deliverable')
                 ) AS v(name, kind)
            WHERE p."Id" = i."PackageId" AND p."ClientId" = i."ClientId"
              AND p."Code" = 'PEME-SEAFARER-STD'
              AND i."Name" = v.name
              AND i."Kind" = 'Examination';
            """;

        /// <summary>
        /// S4: the Fit-to-Work Evaluation joins the standard PEME package, after the drug and alcohol test (as in the
        /// mockup), for a package that doesn't list it yet.
        /// </summary>
        private const string FitToWorkEvaluationSql = """
            INSERT INTO "MedicalPackageInclusions" ("ClientId", "PackageId", "Name", "IsConditional", "SortOrder", "Kind", "CreatedAt")
            SELECT p."ClientId", p."Id", 'Fit-to-Work Evaluation', FALSE,
                   COALESCE((SELECT d."SortOrder" + 5 FROM "MedicalPackageInclusions" d
                             WHERE d."PackageId" = p."Id" AND d."Name" = 'Drug & Alcohol Test' ORDER BY d."Id" LIMIT 1), 65),
                   'Evaluation', now()
            FROM "MedicalPackages" p
            WHERE p."Code" = 'PEME-SEAFARER-STD'
              AND NOT EXISTS (SELECT 1 FROM "MedicalPackageInclusions" i
                              WHERE i."PackageId" = p."Id" AND i."Name" = 'Fit-to-Work Evaluation');
            """;

        /// <summary>S5: the reschedule reasons (TODO(product-review): marked for review).</summary>
        private const string RescheduleReasonsSql = """
            INSERT INTO "RescheduleReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('crew-unavailable', 'Crew member unavailable', 10),
                ('clinic-request', 'Requested by the clinic', 20),
                ('vessel-schedule-change', 'Vessel schedule change', 30),
                ('other', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "RescheduleReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = v.code);
            """;

        /// <summary>S6: the standard Appointment Confirmation document type.</summary>
        private const string AppointmentConfirmationSql = """
            INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", 'APPOINTMENT_CONFIRMATION', 'Appointment Confirmation', 50, TRUE, now()
            FROM "Clients" c
            WHERE NOT EXISTS (SELECT 1 FROM "DocumentTypes" t WHERE t."ClientId" = c."Id" AND t."Code" = 'APPOINTMENT_CONFIRMATION');
            """;

        /// <summary>S5: the reschedule history is append-only, like the status history (the same function).</summary>
        private const string AppendOnlyScheduleChangesSql = """
            DROP TRIGGER IF EXISTS "TR_MedicalRequestScheduleChanges_AppendOnly" ON "MedicalRequestScheduleChanges";
            CREATE TRIGGER "TR_MedicalRequestScheduleChanges_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestScheduleChanges"
                FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(InclusionKindsSql);
            migrationBuilder.Sql(FitToWorkEvaluationSql);
            migrationBuilder.Sql(RescheduleReasonsSql);
            migrationBuilder.Sql(AppointmentConfirmationSql);
            migrationBuilder.Sql(AppendOnlyScheduleChangesSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only what this migration added and nothing refers to; the kinds go back to the column default.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_MedicalRequestScheduleChanges_AppendOnly" ON "MedicalRequestScheduleChanges";
                DELETE FROM "DocumentTypes" t
                WHERE t."Code" = 'APPOINTMENT_CONFIRMATION'
                  AND NOT EXISTS (SELECT 1 FROM "MedicalRequestAttachments" a WHERE a."DocumentTypeId" = t."Id")
                  AND NOT EXISTS (SELECT 1 FROM "PackageRequiredDocumentTypes" r WHERE r."DocumentTypeId" = t."Id");
                DELETE FROM "RescheduleReasons";
                DELETE FROM "MedicalPackageInclusions" i
                USING "MedicalPackages" p
                WHERE p."Id" = i."PackageId" AND p."Code" = 'PEME-SEAFARER-STD' AND i."Name" = 'Fit-to-Work Evaluation';
                UPDATE "MedicalPackageInclusions" SET "Kind" = 'Examination';
                """);
        }
    }
}
