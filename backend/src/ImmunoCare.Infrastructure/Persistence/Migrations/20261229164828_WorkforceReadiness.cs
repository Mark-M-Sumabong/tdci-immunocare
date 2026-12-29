using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkforceReadiness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReadinessMarginDays",
                table: "Clients",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ReadinessTargetPercent",
                table: "Clients",
                type: "integer",
                nullable: false,
                defaultValue: 95);

            migrationBuilder.CreateIndex(
                name: "IX_CrewDeployments_ClientId_Status_JoiningDate",
                table: "CrewDeployments",
                columns: new[] { "ClientId", "Status", "JoiningDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_ReadinessMarginDays",
                table: "Clients",
                sql: "\"ReadinessMarginDays\" BETWEEN 0 AND 730");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_ReadinessTargetPercent",
                table: "Clients",
                sql: "\"ReadinessTargetPercent\" BETWEEN 1 AND 100");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CrewDeployments_ClientId_Status_JoiningDate",
                table: "CrewDeployments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_ReadinessMarginDays",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_ReadinessTargetPercent",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "ReadinessMarginDays",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "ReadinessTargetPercent",
                table: "Clients");
        }
    }
}
