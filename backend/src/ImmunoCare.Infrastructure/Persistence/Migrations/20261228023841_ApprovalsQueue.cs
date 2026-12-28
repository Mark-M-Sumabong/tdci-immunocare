using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApprovalsQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestStatusHistory_Decisions",
                table: "MedicalRequestStatusHistory",
                columns: new[] { "ClientId", "MedicalRequestId", "ToStatus", "ChangedAt" },
                filter: "\"FromStatus\" = 'PendingApproval'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MedicalRequestStatusHistory_Decisions",
                table: "MedicalRequestStatusHistory");
        }
    }
}
