using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequestReopen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReopenedFromId",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_ReopenedFromId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "ReopenedFromId" },
                unique: true,
                filter: "\"ReopenedFromId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRequests_MedicalRequests_ClientId_ReopenedFromId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "ReopenedFromId" },
                principalTable: "MedicalRequests",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The start-up sync adds the Reopen reasons; code from before this migration can't read them.
            migrationBuilder.Sql("""DELETE FROM "ChangeReasons" WHERE "Set" = 'Reopen';""");

            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRequests_MedicalRequests_ClientId_ReopenedFromId",
                table: "MedicalRequests");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_ReopenedFromId",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ReopenedFromId",
                table: "MedicalRequests");
        }
    }
}
