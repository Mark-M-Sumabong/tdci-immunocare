using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Request actions, Part C (medical-request-actions.md, decision 8): an appointment can be moved before the clinic
    /// confirms it, and a move to another clinic clears the confirmation, so a reschedule no longer needs one. Only the
    /// check constraint changes; no data does.
    /// </summary>
    public partial class RescheduleChangeRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_ScheduleConfirmation",
                table: "MedicalRequests");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_ScheduleConfirmation",
                table: "MedicalRequests",
                sql: "(\"ScheduleConfirmedAt\" IS NULL) = (\"ScheduleReference\" IS NULL) AND (\"ScheduleConfirmedAt\" IS NULL) = (\"ScheduleConfirmedBy\" IS NULL) AND (\"ScheduleConfirmedAt\" IS NULL OR \"AppointmentDate\" IS NOT NULL) AND (\"ScheduleConfirmationDocumentId\" IS NULL OR \"ScheduleConfirmedAt\" IS NOT NULL) AND \"RescheduleCount\" >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_ScheduleConfirmation",
                table: "MedicalRequests");

            // NOT VALID: rows this migration made possible stay. The old rule holds for every later write, so such a row
            // can't be changed until its new clinic confirms.
            migrationBuilder.Sql("""
                ALTER TABLE "MedicalRequests" ADD CONSTRAINT "CK_MedicalRequests_ScheduleConfirmation" CHECK (
                    ("ScheduleConfirmedAt" IS NULL) = ("ScheduleReference" IS NULL)
                    AND ("ScheduleConfirmedAt" IS NULL) = ("ScheduleConfirmedBy" IS NULL)
                    AND ("ScheduleConfirmedAt" IS NULL OR "AppointmentDate" IS NOT NULL)
                    AND ("ScheduleConfirmationDocumentId" IS NULL OR "ScheduleConfirmedAt" IS NOT NULL)
                    AND ("RescheduleCount" = 0 OR "ScheduleConfirmedAt" IS NOT NULL)
                    AND "RescheduleCount" >= 0) NOT VALID;
                """);
        }
    }
}
