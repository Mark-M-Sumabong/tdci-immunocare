using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Document verification's data for the clients and requests that exist now (medical-request-document-verification.md,
    /// section 3). Values are fixed here (not read from code) so this migration always does the same thing; clients
    /// created later get them from the start-up sync. Each statement changes only what is missing or still standard,
    /// so running it again changes nothing.
    /// </summary>
    public partial class DocumentVerificationData : Migration
    {
        /// <summary>
        /// The vaccination record's condition, as <c>StandardDocumentTypes.PanamaFlagCondition</c> serializes it
        /// (a unit test keeps the two equal).
        /// </summary>
        public const string PanamaFlagCondition = """{"all":[{"input":"flagState","op":"in","values":["PA"]}],"note":"flag-state"}""";

        /// <summary>D5: why a document is rejected (TODO(product-review): marked for review).</summary>
        private const string RejectionReasonsSql = """
            INSERT INTO "DocumentRejectionReasons" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('illegible', 'Illegible', 10),
                ('expired', 'Expired', 20),
                ('wrong-document', 'Wrong document', 30),
                ('incomplete', 'Incomplete', 40),
                ('other', 'Other', 90)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "DocumentRejectionReasons" r WHERE r."ClientId" = c."Id" AND r."Code" = v.code);
            """;

        /// <summary>Section 3.3: the two new standard types (TODO(product-review)).</summary>
        private const string DocumentTypesSql = """
            INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "Sensitivity", "CreatedAt")
            SELECT c."Id", v.code, v.name, v.sort_order, TRUE, 'Standard', now()
            FROM "Clients" c
            CROSS JOIN (VALUES
                ('REQUEST_FORM_PEME', 'Request Form (PEME)', 5),
                ('INITIAL_REQUIREMENTS_CHECKLIST', 'Initial Requirements Checklist', 7)
            ) AS v(code, name, sort_order)
            WHERE NOT EXISTS (SELECT 1 FROM "DocumentTypes" t WHERE t."ClientId" = c."Id" AND t."Code" = v.code);
            """;

        /// <summary>
        /// Section 3.8: a snapshot for every submitted request without one, from its package's list as it stands
        /// before this migration changes it (the list the request was submitted under). Conditional rows can't be
        /// evaluated here (no flag state is known yet), so they are Unknown; until now every row was Required.
        /// </summary>
        public const string BackfillRequirementsSql = """
            INSERT INTO "MedicalRequestDocumentRequirements"
                ("ClientId", "MedicalRequestId", "DocumentTypeId", "Level", "Condition", "Evaluation", "Backfilled", "SortOrder", "CreatedAt")
            SELECT r."ClientId", r."Id", p."DocumentTypeId", p."Level", p."Condition",
                   CASE WHEN p."Level" = 'Conditional' THEN 'Unknown' ELSE 'Applies' END, TRUE, t."SortOrder", now()
            FROM "MedicalRequests" r
            JOIN "PackageRequiredDocumentTypes" p ON p."ClientId" = r."ClientId" AND p."PackageId" = r."PackageId"
            JOIN "DocumentTypes" t ON t."ClientId" = p."ClientId" AND t."Id" = p."DocumentTypeId"
            WHERE r."Stage" <> 'Draft'
              AND NOT EXISTS (SELECT 1 FROM "MedicalRequestDocumentRequirements" q WHERE q."ClientId" = r."ClientId" AND q."MedicalRequestId" = r."Id");
            """;

        /// <summary>
        /// Section 3.8: the submitted request-creation documents. A request that was approved (still running,
        /// completed, or cancelled after approval) was approved on them: Verified, marked as backfilled, no reviewer.
        /// Pending Approval, Rejected and cancelled before approval: Pending Review.
        /// </summary>
        public const string BackfillVerificationSql = """
            UPDATE "MedicalRequestAttachments" a
            SET "VerificationStatus" = CASE
                    WHEN r."Stage" IN ('Approved', 'Scheduled', 'InProgress', 'ForReview', 'Completed')
                      OR EXISTS (SELECT 1 FROM "MedicalRequestStatusHistory" h WHERE h."MedicalRequestId" = r."Id" AND h."ToStatus" = 'Approved')
                    THEN 'Verified' ELSE 'PendingReview' END,
                "VerificationBackfilled" = (r."Stage" IN ('Approved', 'Scheduled', 'InProgress', 'ForReview', 'Completed')
                      OR EXISTS (SELECT 1 FROM "MedicalRequestStatusHistory" h WHERE h."MedicalRequestId" = r."Id" AND h."ToStatus" = 'Approved'))
            FROM "MedicalRequests" r
            WHERE r."ClientId" = a."ClientId" AND r."Id" = a."MedicalRequestId"
              AND r."Stage" <> 'Draft'
              AND a."Stage" = 'request-creation' AND a."IncludeInRequest" AND a."DeletedAt" IS NULL
              AND a."VerificationStatus" IS NULL;
            """;

        /// <summary>
        /// Section 3.3: the standard seafarer PEME package moves to the new list, only where a client's list is still
        /// exactly the old standard one (the four types, all Required, no condition). A client's own list is left as it is.
        /// </summary>
        private const string PemeRequirementsSql = $$"""
            WITH standard AS (
                SELECT p."ClientId", p."Id" AS "PackageId"
                FROM "MedicalPackages" p
                WHERE p."Code" = 'PEME-SEAFARER-STD'
                  AND (SELECT array_agg(t."Code" ORDER BY t."Code")
                       FROM "PackageRequiredDocumentTypes" q
                       JOIN "DocumentTypes" t ON t."ClientId" = q."ClientId" AND t."Id" = q."DocumentTypeId"
                       WHERE q."ClientId" = p."ClientId" AND q."PackageId" = p."Id" AND q."Level" = 'Required' AND q."Condition" IS NULL)
                      = ARRAY['CREW_INFO_SHEET', 'PREVIOUS_MEDICAL_RECORD', 'VACCINATION_RECORD', 'VALID_ID_PASSPORT']::varchar[]
                  AND (SELECT count(*) FROM "PackageRequiredDocumentTypes" q WHERE q."ClientId" = p."ClientId" AND q."PackageId" = p."Id") = 4
            ),
            optional AS (
                UPDATE "PackageRequiredDocumentTypes" q SET "Level" = 'Optional'
                FROM standard s, "DocumentTypes" t
                WHERE q."ClientId" = s."ClientId" AND q."PackageId" = s."PackageId"
                  AND t."ClientId" = q."ClientId" AND t."Id" = q."DocumentTypeId" AND t."Code" = 'PREVIOUS_MEDICAL_RECORD'
            ),
            conditional AS (
                UPDATE "PackageRequiredDocumentTypes" q SET "Level" = 'Conditional', "Condition" = '{{PanamaFlagCondition}}'
                FROM standard s, "DocumentTypes" t
                WHERE q."ClientId" = s."ClientId" AND q."PackageId" = s."PackageId"
                  AND t."ClientId" = q."ClientId" AND t."Id" = q."DocumentTypeId" AND t."Code" = 'VACCINATION_RECORD'
            )
            INSERT INTO "PackageRequiredDocumentTypes" ("ClientId", "PackageId", "DocumentTypeId", "Level", "CreatedAt")
            SELECT s."ClientId", s."PackageId", t."Id", 'Required', now()
            FROM standard s
            JOIN "DocumentTypes" t ON t."ClientId" = s."ClientId" AND t."Code" IN ('REQUEST_FORM_PEME', 'INITIAL_REQUIREMENTS_CHECKLIST');
            """;

        /// <summary>D3 to D5: the review history is append-only, like the status history (the same function).</summary>
        private const string AppendOnlyReviewsSql = """
            DROP TRIGGER IF EXISTS "TR_MedicalRequestDocumentReviews_AppendOnly" ON "MedicalRequestDocumentReviews";
            CREATE TRIGGER "TR_MedicalRequestDocumentReviews_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestDocumentReviews"
                FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RejectionReasonsSql);
            migrationBuilder.Sql(DocumentTypesSql);

            // The snapshot first: it records each request's list before the package list changes.
            migrationBuilder.Sql(BackfillRequirementsSql);
            migrationBuilder.Sql(BackfillVerificationSql);
            migrationBuilder.Sql(PemeRequirementsSql);
            migrationBuilder.Sql(AppendOnlyReviewsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The rows and columns go with the schema migration; this puts the standard package list back as it was.
            migrationBuilder.Sql($$"""
                DROP TRIGGER IF EXISTS "TR_MedicalRequestDocumentReviews_AppendOnly" ON "MedicalRequestDocumentReviews";
                DELETE FROM "PackageRequiredDocumentTypes" q
                USING "DocumentTypes" t
                WHERE t."ClientId" = q."ClientId" AND t."Id" = q."DocumentTypeId"
                  AND t."Code" IN ('REQUEST_FORM_PEME', 'INITIAL_REQUIREMENTS_CHECKLIST');
                UPDATE "PackageRequiredDocumentTypes" SET "Level" = 'Required', "Condition" = NULL
                WHERE "Level" <> 'Required' AND ("Condition" IS NULL OR "Condition" = '{{PanamaFlagCondition}}');
                """);
        }
    }
}
