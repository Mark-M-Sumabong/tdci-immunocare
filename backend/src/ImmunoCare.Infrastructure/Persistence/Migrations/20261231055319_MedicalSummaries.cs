using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MedicalSummaries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications");

            migrationBuilder.AddColumn<int>(
                name: "MedicalSummaryId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MedicalSummaries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<string>(type: "character varying(21)", maxLength: 21, nullable: false),
                    VerificationCode = table.Column<string>(type: "character(16)", fixedLength: true, maxLength: 16, nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: false),
                    Sections = table.Column<string[]>(type: "text[]", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    StatusSnapshot = table.Column<string>(type: "jsonb", nullable: false),
                    ClinicalSnapshot = table.Column<string>(type: "jsonb", nullable: true),
                    EntryIds = table.Column<List<int>>(type: "integer[]", nullable: false),
                    CertificateIds = table.Column<List<int>>(type: "integer[]", nullable: false),
                    GeneratedBy = table.Column<int>(type: "integer", nullable: false),
                    GeneratedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalSummaries", x => x.Id);
                    table.UniqueConstraint("AK_MedicalSummaries_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_MedicalSummaries_Period", "\"PeriodFrom\" <= \"PeriodTo\"");
                    table.ForeignKey(
                        name: "FK_MedicalSummaries_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalSummaries_CrewMembers_ClientId_CrewMemberId",
                        columns: x => new { x.ClientId, x.CrewMemberId },
                        principalTable: "CrewMembers",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalSummaries_Users_ClientId_GeneratedBy",
                        columns: x => new { x.ClientId, x.GeneratedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SummaryTemplates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Sections = table.Column<string[]>(type: "text[]", nullable: false),
                    Format = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SummaryTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SummaryTemplates_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SummaryTemplates_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrewGeneratedDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalSummaryId = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewGeneratedDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrewGeneratedDocuments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewGeneratedDocuments_MedicalSummaries_ClientId_MedicalSum~",
                        columns: x => new { x.ClientId, x.MedicalSummaryId },
                        principalTable: "MedicalSummaries",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalSummaryShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalSummaryId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    SharedBy = table.Column<int>(type: "integer", nullable: false),
                    SharedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalSummaryShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalSummaryShares_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalSummaryShares_MedicalSummaries_ClientId_MedicalSumma~",
                        columns: x => new { x.ClientId, x.MedicalSummaryId },
                        principalTable: "MedicalSummaries",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalSummaryShares_Users_ClientId_SharedBy",
                        columns: x => new { x.ClientId, x.SharedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalSummaryShares_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ', 'CMR', 'MRU', 'MSU')");

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_MedicalSummaryId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "MedicalSummaryId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications",
                sql: "num_nonnulls(\"MedicalRequestId\", \"RecordUpdateRequestId\", \"MedicalSummaryId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_CrewGeneratedDocuments_ClientId_MedicalSummaryId_Level",
                table: "CrewGeneratedDocuments",
                columns: new[] { "ClientId", "MedicalSummaryId", "Level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrewGeneratedDocuments_StorageKey",
                table: "CrewGeneratedDocuments",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalSummaries_ClientId_CrewMemberId_GeneratedAt",
                table: "MedicalSummaries",
                columns: new[] { "ClientId", "CrewMemberId", "GeneratedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalSummaries_ClientId_GeneratedBy",
                table: "MedicalSummaries",
                columns: new[] { "ClientId", "GeneratedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalSummaries_ClientId_IdempotencyKey",
                table: "MedicalSummaries",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalSummaries_ClientId_Number",
                table: "MedicalSummaries",
                columns: new[] { "ClientId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalSummaryShares_ClientId_MedicalSummaryId_UserId",
                table: "MedicalSummaryShares",
                columns: new[] { "ClientId", "MedicalSummaryId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalSummaryShares_ClientId_SharedBy",
                table: "MedicalSummaryShares",
                columns: new[] { "ClientId", "SharedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalSummaryShares_ClientId_UserId",
                table: "MedicalSummaryShares",
                columns: new[] { "ClientId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_SummaryTemplates_ClientId_UserId_Name",
                table: "SummaryTemplates",
                columns: new[] { "ClientId", "UserId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_MedicalSummaries_ClientId_MedicalSummary~",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "MedicalSummaryId" },
                principalTable: "MedicalSummaries",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Going back loses the summaries, so their notices and their counter go too: the older checks don't allow them.
            migrationBuilder.Sql("DELETE FROM \"InAppNotifications\" WHERE \"MedicalSummaryId\" IS NOT NULL;");
            migrationBuilder.Sql("DELETE FROM \"RequestNumberCounters\" WHERE \"Series\" = 'MSU';");

            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_MedicalSummaries_ClientId_MedicalSummary~",
                table: "InAppNotifications");

            migrationBuilder.DropTable(
                name: "CrewGeneratedDocuments");

            migrationBuilder.DropTable(
                name: "MedicalSummaryShares");

            migrationBuilder.DropTable(
                name: "SummaryTemplates");

            migrationBuilder.DropTable(
                name: "MedicalSummaries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_MedicalSummaryId",
                table: "InAppNotifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "MedicalSummaryId",
                table: "InAppNotifications");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestNumberCounters_Series",
                table: "RequestNumberCounters",
                sql: "\"Series\" IN ('MR', 'IMC-REQ', 'CMR', 'MRU')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications",
                sql: "(\"MedicalRequestId\" IS NULL) <> (\"RecordUpdateRequestId\" IS NULL)");
        }
    }
}
