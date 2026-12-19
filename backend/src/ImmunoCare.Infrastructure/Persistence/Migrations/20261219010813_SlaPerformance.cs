using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SlaPerformance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClientSlaSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    RiskSlackDays = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: false),
                    MedianMinimumSamples = table.Column<int>(type: "integer", nullable: false),
                    MinimumSampleSize = table.Column<int>(type: "integer", nullable: false),
                    NeedsBusinessReview = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientSlaSettings", x => x.Id);
                    table.CheckConstraint("CK_ClientSlaSettings_RiskSlackDays", "\"RiskSlackDays\" >= 0 AND \"RiskSlackDays\" <= 30");
                    table.CheckConstraint("CK_ClientSlaSettings_Samples", "\"MedianMinimumSamples\" BETWEEN 1 AND 1000 AND \"MinimumSampleSize\" BETWEEN 1 AND 1000");
                    table.ForeignKey(
                        name: "FK_ClientSlaSettings_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestSlaOutcomes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    SlaResult = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    TargetWorkingDays = table.Column<int>(type: "integer", nullable: false),
                    SlaDays = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    ApprovalDays = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    ClinicDays = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    OverallDays = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    Backfilled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestSlaOutcomes", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestSlaOutcomes_CompletedOnly", "\"Outcome\" = 'Completed' OR (\"SlaResult\" IS NULL AND \"SlaDays\" IS NULL AND \"OverallDays\" IS NULL)");
                    table.CheckConstraint("CK_MedicalRequestSlaOutcomes_Days", "(\"SlaDays\" IS NULL OR \"SlaDays\" >= 0) AND (\"ApprovalDays\" IS NULL OR \"ApprovalDays\" >= 0) AND (\"ClinicDays\" IS NULL OR \"ClinicDays\" >= 0) AND (\"OverallDays\" IS NULL OR \"OverallDays\" >= 0)");
                    table.CheckConstraint("CK_MedicalRequestSlaOutcomes_Month", "date_part('day', \"EndedMonth\") = 1");
                    table.CheckConstraint("CK_MedicalRequestSlaOutcomes_Target", "\"TargetWorkingDays\" >= 1");
                    table.ForeignKey(
                        name: "FK_MedicalRequestSlaOutcomes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestSlaOutcomes_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestSlaOutcomes_MedicalRequestPurposes_ClientId_P~",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestSlaOutcomes_MedicalRequests_ClientId_MedicalR~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestStepDurations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: true),
                    StepKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    StepNumber = table.Column<int>(type: "integer", nullable: false),
                    Days = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    TargetDays = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: false),
                    OnTime = table.Column<bool>(type: "boolean", nullable: true),
                    EndedMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestStepDurations", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestStepDurations_Days", "\"Days\" >= 0 AND \"TargetDays\" >= 0");
                    table.CheckConstraint("CK_MedicalRequestStepDurations_Month", "date_part('day', \"EndedMonth\") = 1");
                    table.CheckConstraint("CK_MedicalRequestStepDurations_Step", "\"StepNumber\" BETWEEN 1 AND 6");
                    table.ForeignKey(
                        name: "FK_MedicalRequestStepDurations_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestStepDurations_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestStepDurations_MedicalRequestPurposes_ClientId~",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestStepDurations_MedicalRequests_ClientId_Medica~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClientSlaSettings_ClientId",
                table: "ClientSlaSettings",
                column: "ClientId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestSlaOutcomes_ClientId_ClinicId_EndedMonth",
                table: "MedicalRequestSlaOutcomes",
                columns: new[] { "ClientId", "ClinicId", "EndedMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestSlaOutcomes_ClientId_MedicalRequestId",
                table: "MedicalRequestSlaOutcomes",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestSlaOutcomes_ClientId_PurposeId_EndedMonth",
                table: "MedicalRequestSlaOutcomes",
                columns: new[] { "ClientId", "PurposeId", "EndedMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestStepDurations_ClientId_ClinicId",
                table: "MedicalRequestStepDurations",
                columns: new[] { "ClientId", "ClinicId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestStepDurations_ClientId_MedicalRequestId_StepK~",
                table: "MedicalRequestStepDurations",
                columns: new[] { "ClientId", "MedicalRequestId", "StepKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestStepDurations_ClientId_PurposeId_StepKey_Ende~",
                table: "MedicalRequestStepDurations",
                columns: new[] { "ClientId", "PurposeId", "StepKey", "EndedMonth" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClientSlaSettings");

            migrationBuilder.DropTable(
                name: "MedicalRequestSlaOutcomes");

            migrationBuilder.DropTable(
                name: "MedicalRequestStepDurations");
        }
    }
}
