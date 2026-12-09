using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MedicalExamination : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CheckedInAt",
                table: "MedicalRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CheckedInBy",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CompletedAt",
                table: "MedicalRequestProcedures",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WaiveReasonCode",
                table: "MedicalRequestProcedures",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Sensitivity",
                table: "DocumentTypes",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Standard");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_MedicalRequestProcedures_ClientId_Id",
                table: "MedicalRequestProcedures",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.CreateTable(
                name: "MedicalRequestProcedureChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestProcedureId = table.Column<int>(type: "integer", nullable: false),
                    FromStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ToStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReasonCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ChangedBy = table.Column<int>(type: "integer", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestProcedureChanges", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestProcedureChanges_Details", "(\"ToStatus\" = 'Completed') = (\"CompletedAt\" IS NOT NULL) AND (\"ToStatus\" = 'Waived') = (\"ReasonCode\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcedureChanges_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcedureChanges_MedicalRequestProcedures_Cli~",
                        columns: x => new { x.ClientId, x.MedicalRequestProcedureId },
                        principalTable: "MedicalRequestProcedures",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcedureChanges_MedicalRequests_ClientId_Med~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WaiveReasons",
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
                    table.PrimaryKey("PK_WaiveReasons", x => x.Id);
                    table.CheckConstraint("CK_WaiveReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_WaiveReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_CheckIn",
                table: "MedicalRequests",
                sql: "(\"CheckedInAt\" IS NULL) = (\"CheckedInBy\" IS NULL) AND (\"CheckedInAt\" IS NULL OR \"ScheduleConfirmedAt\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestProcedures_Progress",
                table: "MedicalRequestProcedures",
                sql: "(\"Status\" = 'Completed') = (\"CompletedAt\" IS NOT NULL) AND (\"Status\" = 'Waived') = (\"WaiveReasonCode\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling', 'medical-examination')");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestProcedureChanges_ClientId_MedicalRequestId_Ch~",
                table: "MedicalRequestProcedureChanges",
                columns: new[] { "ClientId", "MedicalRequestId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestProcedureChanges_ClientId_MedicalRequestProce~",
                table: "MedicalRequestProcedureChanges",
                columns: new[] { "ClientId", "MedicalRequestProcedureId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestProcedureChanges_IdempotencyKey",
                table: "MedicalRequestProcedureChanges",
                columns: new[] { "ClientId", "MedicalRequestId", "IdempotencyKey" },
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WaiveReasons_ClientId_Code",
                table: "WaiveReasons",
                columns: new[] { "ClientId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MedicalRequestProcedureChanges");

            migrationBuilder.DropTable(
                name: "WaiveReasons");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_CheckIn",
                table: "MedicalRequests");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_MedicalRequestProcedures_ClientId_Id",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestProcedures_Progress",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "CheckedInAt",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CheckedInBy",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "CompletedAt",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropColumn(
                name: "WaiveReasonCode",
                table: "MedicalRequestProcedures");

            migrationBuilder.DropColumn(
                name: "Sensitivity",
                table: "DocumentTypes");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling')");
        }
    }
}
