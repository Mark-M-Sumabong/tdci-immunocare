using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Request actions, Part B (medical-request-actions.md, decision 5): an edit of minor fields is applied without an
    /// approval, and a draft can be withdrawn without ever being submitted (the first check refused that). Only the two
    /// check constraints change; no data does.
    /// </summary>
    public partial class EditChangeRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ChangeRequests_Approval",
                table: "ChangeRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ChangeRequests_Draft",
                table: "ChangeRequests");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ChangeRequests_Approval",
                table: "ChangeRequests",
                sql: "\"Kind\" = 'Escalation' OR (\"Kind\" = 'Edit' AND \"Status\" = 'Applied') OR \"Status\" = 'Draft' OR \"Status\" = 'Withdrawn' OR \"ApprovalInstanceId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ChangeRequests_Draft",
                table: "ChangeRequests",
                sql: "CASE \"Status\" WHEN 'Draft' THEN \"SubmittedAt\" IS NULL WHEN 'Withdrawn' THEN TRUE ELSE \"SubmittedAt\" IS NOT NULL END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ChangeRequests_Approval",
                table: "ChangeRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ChangeRequests_Draft",
                table: "ChangeRequests");

            // NOT VALID: rows this migration made possible stay; the old rules hold for new rows only.
            migrationBuilder.Sql("""
                ALTER TABLE "ChangeRequests" ADD CONSTRAINT "CK_ChangeRequests_Approval"
                    CHECK ("Kind" = 'Escalation' OR "Status" = 'Draft' OR "Status" = 'Withdrawn' OR "ApprovalInstanceId" IS NOT NULL) NOT VALID;
                ALTER TABLE "ChangeRequests" ADD CONSTRAINT "CK_ChangeRequests_Draft"
                    CHECK (("Status" = 'Draft') = ("SubmittedAt" IS NULL)) NOT VALID;
                """);
        }
    }
}
