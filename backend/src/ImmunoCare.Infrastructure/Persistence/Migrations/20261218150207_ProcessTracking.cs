using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProcessTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProcessDefinitions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    NeedsBusinessReview = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessDefinitions", x => x.Id);
                    table.UniqueConstraint("AK_ProcessDefinitions_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ProcessDefinitions_Version", "\"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_ProcessDefinitions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProcessDefinitions_MedicalRequestPurposes_ClientId_PurposeId",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestProcessSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ProcessDefinitionId = table.Column<int>(type: "integer", nullable: true),
                    DefinitionVersion = table.Column<int>(type: "integer", nullable: false),
                    Steps = table.Column<string>(type: "jsonb", nullable: false),
                    Backfilled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestProcessSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcessSnapshots_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcessSnapshots_MedicalRequests_ClientId_Med~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestProcessSnapshots_ProcessDefinitions_ClientId_~",
                        columns: x => new { x.ClientId, x.ProcessDefinitionId },
                        principalTable: "ProcessDefinitions",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProcessDefinitionSteps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ProcessDefinitionId = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ResponsibleRole = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    TargetWorkingDays = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: false),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    StartsWhen = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessDefinitionSteps", x => x.Id);
                    table.CheckConstraint("CK_ProcessDefinitionSteps_SortOrder", "\"SortOrder\" BETWEEN 1 AND 6");
                    table.CheckConstraint("CK_ProcessDefinitionSteps_Target", "\"TargetWorkingDays\" >= 0 AND \"TargetWorkingDays\" <= 30 AND \"TargetWorkingDays\" * 2 = trunc(\"TargetWorkingDays\" * 2)");
                    table.ForeignKey(
                        name: "FK_ProcessDefinitionSteps_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProcessDefinitionSteps_ProcessDefinitions_ClientId_ProcessD~",
                        columns: x => new { x.ClientId, x.ProcessDefinitionId },
                        principalTable: "ProcessDefinitions",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestProcessSnapshots_ClientId_MedicalRequestId",
                table: "MedicalRequestProcessSnapshots",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestProcessSnapshots_ClientId_ProcessDefinitionId",
                table: "MedicalRequestProcessSnapshots",
                columns: new[] { "ClientId", "ProcessDefinitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProcessDefinitions_Active",
                table: "ProcessDefinitions",
                columns: new[] { "ClientId", "PurposeId" },
                unique: true,
                filter: "\"IsActive\"")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessDefinitions_ClientId_PurposeId_Version",
                table: "ProcessDefinitions",
                columns: new[] { "ClientId", "PurposeId", "Version" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessDefinitionSteps_ClientId_ProcessDefinitionId_Key",
                table: "ProcessDefinitionSteps",
                columns: new[] { "ClientId", "ProcessDefinitionId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessDefinitionSteps_ClientId_ProcessDefinitionId_SortOrd~",
                table: "ProcessDefinitionSteps",
                columns: new[] { "ClientId", "ProcessDefinitionId", "SortOrder" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MedicalRequestProcessSnapshots");

            migrationBuilder.DropTable(
                name: "ProcessDefinitionSteps");

            migrationBuilder.DropTable(
                name: "ProcessDefinitions");
        }
    }
}
