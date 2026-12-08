using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClinicScheduling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RescheduleCount",
                table: "MedicalRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ScheduleConfirmationDocumentId",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ScheduleConfirmedAt",
                table: "MedicalRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScheduleConfirmedBy",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScheduleReference",
                table: "MedicalRequests",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Stage",
                table: "MedicalRequestAttachments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "request-creation");

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "MedicalPackageInclusions",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Examination");

            migrationBuilder.CreateTable(
                name: "MedicalRequestProcedures",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    IsConditional = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    StatusChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StatusChangedBy = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestProcedures", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestProcedures_Name", "length(btrim(\"Name\")) > 0");
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcedures_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcedures_MedicalRequests_ClientId_MedicalRe~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestScheduleChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    FromClinicId = table.Column<int>(type: "integer", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FromStartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    FromTimeZoneId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ToClinicId = table.Column<int>(type: "integer", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToStartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    ToTimeZoneId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_MedicalRequestScheduleChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalRequestScheduleChanges_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestScheduleChanges_Clinics_ClientId_FromClinicId",
                        columns: x => new { x.ClientId, x.FromClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestScheduleChanges_Clinics_ClientId_ToClinicId",
                        columns: x => new { x.ClientId, x.ToClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestScheduleChanges_MedicalRequests_ClientId_Medi~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RescheduleReasons",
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
                    table.PrimaryKey("PK_RescheduleReasons", x => x.Id);
                    table.CheckConstraint("CK_RescheduleReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_RescheduleReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_ScheduleConfirmation",
                table: "MedicalRequests",
                sql: "(\"ScheduleConfirmedAt\" IS NULL) = (\"ScheduleReference\" IS NULL) AND (\"ScheduleConfirmedAt\" IS NULL) = (\"ScheduleConfirmedBy\" IS NULL) AND (\"ScheduleConfirmedAt\" IS NULL OR \"AppointmentDate\" IS NOT NULL) AND (\"ScheduleConfirmationDocumentId\" IS NULL OR \"ScheduleConfirmedAt\" IS NOT NULL) AND (\"RescheduleCount\" = 0 OR \"ScheduleConfirmedAt\" IS NOT NULL) AND \"RescheduleCount\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_ScheduleReference",
                table: "MedicalRequests",
                sql: "\"ScheduleReference\" IS NULL OR \"ScheduleReference\" ~ '^[A-Za-z0-9/_.-]{1,50}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling')");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestProcedures_ClientId_MedicalRequestId_SortOrder",
                table: "MedicalRequestProcedures",
                columns: new[] { "ClientId", "MedicalRequestId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestScheduleChanges_ClientId_FromClinicId",
                table: "MedicalRequestScheduleChanges",
                columns: new[] { "ClientId", "FromClinicId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestScheduleChanges_ClientId_MedicalRequestId_Cha~",
                table: "MedicalRequestScheduleChanges",
                columns: new[] { "ClientId", "MedicalRequestId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestScheduleChanges_ClientId_ToClinicId",
                table: "MedicalRequestScheduleChanges",
                columns: new[] { "ClientId", "ToClinicId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestScheduleChanges_IdempotencyKey",
                table: "MedicalRequestScheduleChanges",
                columns: new[] { "ClientId", "MedicalRequestId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RescheduleReasons_ClientId_Code",
                table: "RescheduleReasons",
                columns: new[] { "ClientId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MedicalRequestProcedures");

            migrationBuilder.DropTable(
                name: "MedicalRequestScheduleChanges");

            migrationBuilder.DropTable(
                name: "RescheduleReasons");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_ScheduleConfirmation",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_ScheduleReference",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "RescheduleCount",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ScheduleConfirmationDocumentId",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ScheduleConfirmedAt",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ScheduleConfirmedBy",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ScheduleReference",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "MedicalPackageInclusions");
        }
    }
}
