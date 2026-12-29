using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The medical record wizard's drafts (crew-medical-records.md, module C1): the vessel when a draft was started, the
    /// certificate a new one was chosen to replace, the withdrawals an update plans, and one draft per author, crew member
    /// and mode. Changes no existing row.
    /// </summary>
    public partial class CrewRecordDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StartVesselId",
                table: "MedicalRecordEntries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReplacesCertificateId",
                table: "CrewCertificates",
                type: "integer",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_CrewCertificates_ClientId_CrewMemberId_Id",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CrewMemberId", "Id" });

            migrationBuilder.CreateTable(
                name: "CrewCertificateWithdrawals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    CrewMemberId = table.Column<int>(type: "integer", nullable: false),
                    EntryId = table.Column<int>(type: "integer", nullable: false),
                    CertificateId = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrewCertificateWithdrawals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrewCertificateWithdrawals_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificateWithdrawals_CrewCertificates_ClientId_CrewMe~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.CertificateId },
                        principalTable: "CrewCertificates",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrewCertificateWithdrawals_MedicalRecordEntries_ClientId_Cr~",
                        columns: x => new { x.ClientId, x.CrewMemberId, x.EntryId },
                        principalTable: "MedicalRecordEntries",
                        principalColumns: new[] { "ClientId", "CrewMemberId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_ClientId_StartVesselId",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "StartVesselId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_OneDraft",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CreatedBy", "CrewMemberId", "Kind" },
                unique: true,
                filter: "\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRecordEntries_OneUpdateDraft",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "CreatedBy", "CrewMemberId" },
                unique: true,
                filter: "\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificates_ClientId_CrewMemberId_CertificateTypeId_R~1",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CrewMemberId", "CertificateTypeId", "ReplacesCertificateId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificateWithdrawals_ClientId_CrewMemberId_Certificat~",
                table: "CrewCertificateWithdrawals",
                columns: new[] { "ClientId", "CrewMemberId", "CertificateId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificateWithdrawals_ClientId_CrewMemberId_EntryId",
                table: "CrewCertificateWithdrawals",
                columns: new[] { "ClientId", "CrewMemberId", "EntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrewCertificateWithdrawals_ClientId_EntryId_CertificateId",
                table: "CrewCertificateWithdrawals",
                columns: new[] { "ClientId", "EntryId", "CertificateId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CrewCertificates_ReplacesCertificate",
                table: "CrewCertificates",
                columns: new[] { "ClientId", "CrewMemberId", "CertificateTypeId", "ReplacesCertificateId" },
                principalTable: "CrewCertificates",
                principalColumns: new[] { "ClientId", "CrewMemberId", "CertificateTypeId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRecordEntries_Vessels_ClientId_StartVesselId",
                table: "MedicalRecordEntries",
                columns: new[] { "ClientId", "StartVesselId" },
                principalTable: "Vessels",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CrewCertificates_ReplacesCertificate",
                table: "CrewCertificates");

            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRecordEntries_Vessels_ClientId_StartVesselId",
                table: "MedicalRecordEntries");

            migrationBuilder.DropTable(
                name: "CrewCertificateWithdrawals");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_ClientId_StartVesselId",
                table: "MedicalRecordEntries");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_OneDraft",
                table: "MedicalRecordEntries");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRecordEntries_OneUpdateDraft",
                table: "MedicalRecordEntries");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_CrewCertificates_ClientId_CrewMemberId_Id",
                table: "CrewCertificates");

            migrationBuilder.DropIndex(
                name: "IX_CrewCertificates_ClientId_CrewMemberId_CertificateTypeId_R~1",
                table: "CrewCertificates");

            migrationBuilder.DropColumn(
                name: "StartVesselId",
                table: "MedicalRecordEntries");

            migrationBuilder.DropColumn(
                name: "ReplacesCertificateId",
                table: "CrewCertificates");
        }
    }
}
