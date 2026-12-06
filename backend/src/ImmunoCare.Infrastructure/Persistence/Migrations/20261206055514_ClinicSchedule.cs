using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClinicSchedule : Migration
    {
        /// <summary>
        /// Existing data (section 12.11): the new clinic columns are added with the defaults existing clinics take
        /// (accredited, active, 30-minute slots for 4 people; section 12.12, decision 6), and every clinic gets its
        /// client's time zone. The defaults stay on the columns, matching the domain's; the time zone's temporary
        /// empty default is dropped, so a clinic is never saved without one. The standard PEME package gets its
        /// typical turnaround of 4 working days where it has none (section 12.7). Values are fixed here (not read from
        /// code) so this migration always does the same thing; clients created later get them from
        /// StandardServiceCoverageSync. Requests, other packages and grants are not touched; running the statements
        /// again changes nothing.
        /// </summary>
        private const string ExistingDataSql = """
            UPDATE "Clinics" k SET "TimeZoneId" = c."TimeZoneId"
            FROM "Clients" c
            WHERE c."Id" = k."ClientId" AND k."TimeZoneId" = '';

            ALTER TABLE "Clinics" ALTER COLUMN "TimeZoneId" DROP DEFAULT;

            UPDATE "MedicalPackages" SET "TypicalTurnaroundWorkingDays" = 4
            WHERE "Code" = 'PEME-SEAFARER-STD' AND "TypicalTurnaroundWorkingDays" IS NULL;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_ClinicId",
                table: "MedicalRequests");

            migrationBuilder.AddColumn<DateOnly>(
                name: "AppointmentDate",
                table: "MedicalRequests",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "AppointmentStartTime",
                table: "MedicalRequests",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AppointmentTimeZoneId",
                table: "MedicalRequests",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ScheduleWarningsAcknowledged",
                table: "MedicalRequests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "TypicalTurnaroundWorkingDays",
                table: "MedicalPackages",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Address",
                table: "Clinics",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CapacityPerSlot",
                table: "Clinics",
                type: "integer",
                nullable: false,
                defaultValue: 4);

            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "Clinics",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAccredited",
                table: "Clinics",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Clinics",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                table: "Clinics",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SlotLengthMinutes",
                table: "Clinics",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<string>(
                name: "TimeZoneId",
                table: "Clinics",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "ClinicAccreditations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicAccreditations", x => x.Id);
                    table.CheckConstraint("CK_ClinicAccreditations_Code", "\"Code\" ~ '^[A-Z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_ClinicAccreditations_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicAccreditations_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClinicClosures",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicClosures", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClinicClosures_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicClosures_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClinicOperatingHours",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    DayOfWeek = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    OpensAt = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    ClosesAt = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicOperatingHours", x => x.Id);
                    table.CheckConstraint("CK_ClinicOperatingHours_DayOfWeek", "\"DayOfWeek\" IN ('Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday')");
                    table.CheckConstraint("CK_ClinicOperatingHours_Interval", "\"OpensAt\" < \"ClosesAt\"");
                    table.ForeignKey(
                        name: "FK_ClinicOperatingHours_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicOperatingHours_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClinicServiceTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    ServiceTypeId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicServiceTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClinicServiceTypes_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicServiceTypes_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClinicServiceTypes_MedicalServiceTypes_ClientId_ServiceType~",
                        columns: x => new { x.ClientId, x.ServiceTypeId },
                        principalTable: "MedicalServiceTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_ClinicId_AppointmentDate",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "ClinicId", "AppointmentDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequests_Appointment",
                table: "MedicalRequests",
                sql: "(\"AppointmentDate\" IS NULL) = (\"AppointmentStartTime\" IS NULL) AND (\"AppointmentDate\" IS NULL) = (\"AppointmentTimeZoneId\" IS NULL) AND (\"AppointmentDate\" IS NULL OR \"ClinicId\" IS NOT NULL) AND (\"AppointmentDate\" IS NOT NULL OR NOT \"ScheduleWarningsAcknowledged\")");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalPackages_TypicalTurnaroundWorkingDays",
                table: "MedicalPackages",
                sql: "\"TypicalTurnaroundWorkingDays\" IS NULL OR \"TypicalTurnaroundWorkingDays\" BETWEEN 1 AND 30");

            migrationBuilder.CreateIndex(
                name: "IX_Clinics_ClientId_IsActive_IsAccredited",
                table: "Clinics",
                columns: new[] { "ClientId", "IsActive", "IsAccredited" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clinics_CapacityPerSlot",
                table: "Clinics",
                sql: "\"CapacityPerSlot\" BETWEEN 1 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clinics_SlotLengthMinutes",
                table: "Clinics",
                sql: "\"SlotLengthMinutes\" BETWEEN 10 AND 240");

            migrationBuilder.Sql(ExistingDataSql);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clinics_TimeZoneId",
                table: "Clinics",
                sql: "\"TimeZoneId\" <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_ClinicAccreditations_ClientId_ClinicId_Code",
                table: "ClinicAccreditations",
                columns: new[] { "ClientId", "ClinicId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicAccreditations_ClientId_Code",
                table: "ClinicAccreditations",
                columns: new[] { "ClientId", "Code" });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicClosures_ClientId_ClinicId_Date",
                table: "ClinicClosures",
                columns: new[] { "ClientId", "ClinicId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicOperatingHours_ClientId_ClinicId_DayOfWeek_OpensAt",
                table: "ClinicOperatingHours",
                columns: new[] { "ClientId", "ClinicId", "DayOfWeek", "OpensAt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicServiceTypes_ClientId_ClinicId_ServiceTypeId",
                table: "ClinicServiceTypes",
                columns: new[] { "ClientId", "ClinicId", "ServiceTypeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicServiceTypes_ClientId_ServiceTypeId",
                table: "ClinicServiceTypes",
                columns: new[] { "ClientId", "ServiceTypeId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClinicAccreditations");

            migrationBuilder.DropTable(
                name: "ClinicClosures");

            migrationBuilder.DropTable(
                name: "ClinicOperatingHours");

            migrationBuilder.DropTable(
                name: "ClinicServiceTypes");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_ClinicId_AppointmentDate",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequests_Appointment",
                table: "MedicalRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalPackages_TypicalTurnaroundWorkingDays",
                table: "MedicalPackages");

            migrationBuilder.DropIndex(
                name: "IX_Clinics_ClientId_IsActive_IsAccredited",
                table: "Clinics");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clinics_CapacityPerSlot",
                table: "Clinics");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clinics_SlotLengthMinutes",
                table: "Clinics");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clinics_TimeZoneId",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "AppointmentDate",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "AppointmentStartTime",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "AppointmentTimeZoneId",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "ScheduleWarningsAcknowledged",
                table: "MedicalRequests");

            migrationBuilder.DropColumn(
                name: "TypicalTurnaroundWorkingDays",
                table: "MedicalPackages");

            migrationBuilder.DropColumn(
                name: "Address",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "CapacityPerSlot",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "Email",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "IsAccredited",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "Phone",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "SlotLengthMinutes",
                table: "Clinics");

            migrationBuilder.DropColumn(
                name: "TimeZoneId",
                table: "Clinics");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_ClinicId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "ClinicId" });
        }
    }
}
