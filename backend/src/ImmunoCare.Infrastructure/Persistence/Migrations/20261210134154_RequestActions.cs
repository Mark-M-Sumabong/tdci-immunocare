using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cancel and Edit (medical-request-actions.md): the cancellation's who, when and reason on the request, the
    /// client's cancel reasons, and the append-only history of detail edits. Their data is in RequestActionsData.
    /// </summary>
    public partial class RequestActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancelReasonCode",
                table: "MedicalRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                table: "MedicalRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CancelledBy",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CancelReasons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CancelReasons", x => x.Id);
                    table.CheckConstraint("CK_CancelReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_CancelReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestDetailEdits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ChangedFields = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    EditedBy = table.Column<int>(type: "integer", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestDetailEdits", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestDetailEdits_ChangedFields", "\"ChangedFields\" ~ '^[a-zA-Z]+(,[a-zA-Z]+)*$'");
                    table.ForeignKey(
                        name: "FK_MedicalRequestDetailEdits_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestDetailEdits_MedicalRequests_ClientId_MedicalR~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_Cancellation",
                table: "MedicalRequests",
                sql: "(\"CancelledAt\" IS NULL) = (\"CancelledBy\" IS NULL) AND (\"CancelledAt\" IS NULL) = (\"CancelReasonCode\" IS NULL) AND (\"CancelledAt\" IS NULL OR \"Stage\" = 'Cancelled')");

            migrationBuilder.CreateIndex(
                name: "IX_CancelReasons_ClientId_Code",
                table: "CancelReasons",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDetailEdits_ClientId_MedicalRequestId_EditedAt",
                table: "MedicalRequestDetailEdits",
                columns: new[] { "ClientId", "MedicalRequestId", "EditedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDetailEdits_IdempotencyKey",
                table: "MedicalRequestDetailEdits",
                columns: new[] { "ClientId", "MedicalRequestId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CancelReasons");

            migrationBuilder.DropTable(
                name: "MedicalRequestDetailEdits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_Cancellation",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CancelReasonCode",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CancelledBy",
                table: "MedicalRequests");
        }
    }
}
