using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FitToWorkFinal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClosingNote",
                table: "MedicalRequests",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DispositionCode",
                table: "MedicalRequests",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FinalizedBy",
                table: "MedicalRequests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceivingTeamName",
                table: "Clients",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CrewMedicalClearances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: false),
                    MedicalResult = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Clearance = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ClearedOn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Readiness = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedBy = table.Column<int>(type: "integer", nullable: false),
                    Superseded = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewMedicalClearances", x => x.Id);
                    table.CheckConstraint("CK_CrewMedicalClearances_Outcome", "(\"Clearance\" = 'Cleared' AND \"Readiness\" = 'ReadyForOnboarding' AND \"ValidUntil\" IS NOT NULL) OR (\"Clearance\" = 'ConditionallyCleared' AND \"Readiness\" = 'ReadyWithRestrictions' AND \"ValidUntil\" IS NOT NULL) OR (\"Clearance\" = 'NotCleared' AND \"Readiness\" = 'NotReady' AND \"ValidUntil\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_CrewMedicalClearances_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewMedicalClearances_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewMedicalClearances_MedicalRequestPurposes_ClientId_Purpo~",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewMedicalClearances_MedicalRequests_ClientId_MedicalReque~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DispositionReasons",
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
                    table.PrimaryKey("PK_DispositionReasons", x => x.Id);
                    table.CheckConstraint("CK_DispositionReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_DispositionReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FinalDocumentRequirements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: true),
                    PackageId = table.Column<int>(type: "integer", nullable: true),
                    DocumentTypeId = table.Column<int>(type: "integer", nullable: false),
                    ClearedOnly = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinalDocumentRequirements", x => x.Id);
                    table.CheckConstraint("CK_FinalDocumentRequirements_Scope", "\"PurposeId\" IS NOT NULL OR \"PackageId\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_FinalDocumentRequirements_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinalDocumentRequirements_DocumentTypes_ClientId_DocumentTy~",
                        columns: x => new { x.ClientId, x.DocumentTypeId },
                        principalTable: "DocumentTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinalDocumentRequirements_MedicalPackages_ClientId_PackageId",
                        columns: x => new { x.ClientId, x.PackageId },
                        principalTable: "MedicalPackages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinalDocumentRequirements_MedicalRequestPurposes_ClientId_P~",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_Finalization",
                table: "MedicalRequests",
                sql: "(\"FinalizedBy\" IS NULL OR (\"Stage\" = 'Completed' AND \"CompletedAt\" IS NOT NULL AND \"ResultsRecordedAt\" IS NOT NULL AND \"Clearance\" <> 'Pending')) AND (\"ClosingNote\" IS NULL OR \"FinalizedBy\" IS NOT NULL) AND (\"FinalizedBy\" IS NULL OR (\"Clearance\" = 'NotCleared') = (\"DispositionCode\" IS NOT NULL)) AND (\"DispositionCode\" IS NULL OR \"FinalizedBy\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalClearances_ClientId_MedicalRequestId",
                table: "CrewMedicalClearances",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalClearances_ClientId_PurposeId",
                table: "CrewMedicalClearances",
                columns: new[] { "ClientId", "PurposeId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewMedicalClearances_Current",
                table: "CrewMedicalClearances",
                columns: new[] { "ClientId", "CrewMemberId", "PurposeId" },
                unique: true,
                filter: "NOT \"Superseded\"");

            migrationBuilder.CreateIndex(
                name: "IX_DispositionReasons_ClientId_Code",
                table: "DispositionReasons",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinalDocumentRequirements_ClientId_DocumentTypeId",
                table: "FinalDocumentRequirements",
                columns: new[] { "ClientId", "DocumentTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_FinalDocumentRequirements_ClientId_PackageId",
                table: "FinalDocumentRequirements",
                columns: new[] { "ClientId", "PackageId" });

            migrationBuilder.CreateIndex(
                name: "IX_FinalDocumentRequirements_ClientId_PurposeId_PackageId_Docu~",
                table: "FinalDocumentRequirements",
                columns: new[] { "ClientId", "PurposeId", "PackageId", "DocumentTypeId" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CrewMedicalClearances");

            migrationBuilder.DropTable(
                name: "DispositionReasons");

            migrationBuilder.DropTable(
                name: "FinalDocumentRequirements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_Finalization",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ClosingNote",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "DispositionCode",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "FinalizedBy",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ReceivingTeamName",
                table: "Clients");
        }
    }
}
