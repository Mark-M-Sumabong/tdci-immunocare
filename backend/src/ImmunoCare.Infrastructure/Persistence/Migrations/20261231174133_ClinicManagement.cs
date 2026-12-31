using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClinicManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "Clinics",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "ClinicAccreditations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Number",
                table: "ClinicAccreditations",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClinicContracts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    Reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EndedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    EndReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicContracts", x => x.Id);
                    table.CheckConstraint("CK_ClinicContracts_Dates", "\"StartsOn\" <= \"EndsOn\"");
                    table.CheckConstraint("CK_ClinicContracts_Ended", "(\"EndedOn\" IS NULL) = (\"EndReason\" IS NULL) AND (\"EndedOn\" IS NULL OR (\"EndedOn\" >= \"StartsOn\" - 1 AND \"EndedOn\" < \"EndsOn\"))");
                    table.CheckConstraint("CK_ClinicContracts_Reference", "length(btrim(\"Reference\")) > 0");
                    table.ForeignKey(
                        name: "FK_ClinicContracts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicContracts_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClinicStatusChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    WasActive = table.Column<bool>(type: "boolean", nullable: false),
                    WasAccredited = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsAccredited = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicStatusChanges", x => x.Id);
                    table.CheckConstraint("CK_ClinicStatusChanges_Changed", "\"WasActive\" <> \"IsActive\" OR \"WasAccredited\" <> \"IsAccredited\"");
                    table.CheckConstraint("CK_ClinicStatusChanges_Reason", "length(btrim(\"Reason\")) > 0");
                    table.ForeignKey(
                        name: "FK_ClinicStatusChanges_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicStatusChanges_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicContracts_ClientId_ClinicId_Reference",
                table: "ClinicContracts",
                columns: new[] { "ClientId", "ClinicId", "Reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicContracts_ClientId_ClinicId_StartsOn",
                table: "ClinicContracts",
                columns: new[] { "ClientId", "ClinicId", "StartsOn" });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicStatusChanges_ClientId_ClinicId_CreatedAt",
                table: "ClinicStatusChanges",
                columns: new[] { "ClientId", "ClinicId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClinicContracts");

            migrationBuilder.DropTable(
                name: "ClinicStatusChanges");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "ClinicAccreditations");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "ClinicAccreditations");
        }
    }
}
