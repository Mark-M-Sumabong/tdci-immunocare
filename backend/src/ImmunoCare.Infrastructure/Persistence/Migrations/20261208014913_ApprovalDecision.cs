using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApprovalDecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IdempotencyKey",
                table: "MedicalRequestStatusHistory",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestStatusHistory_IdempotencyKey",
                table: "MedicalRequestStatusHistory",
                columns: new[] { "ClientId", "MedicalRequestId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MedicalRequestStatusHistory_IdempotencyKey",
                table: "MedicalRequestStatusHistory");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "MedicalRequestStatusHistory");
        }
    }
}
