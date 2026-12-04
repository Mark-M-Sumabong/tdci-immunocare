using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clinics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clinics", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "crew_members",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    family_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    given_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    position = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    readiness = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    available_for_deployment = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    joined_on = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_crew_members", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "readiness_snapshots",
                columns: table => new
                {
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    total_crew = table.Column<int>(type: "integer", nullable: false),
                    medically_ready = table.Column<int>(type: "integer", nullable: false),
                    compliance_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    target_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_readiness_snapshots", x => x.month);
                    table.CheckConstraint("ck_readiness_snapshots_month_start", "EXTRACT(DAY FROM month) = 1");
                });

            migrationBuilder.CreateTable(
                name: "appointments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    crew_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clinic_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointments", x => x.id);
                    table.ForeignKey(
                        name: "fk_appointments_clinics_clinic_id",
                        column: x => x.clinic_id,
                        principalTable: "clinics",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_crew_members_crew_member_id",
                        column: x => x.crew_member_id,
                        principalTable: "crew_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "medical_cases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    crew_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requirement = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_medical_cases", x => x.id);
                    table.ForeignKey(
                        name: "fk_medical_cases_crew_members_crew_member_id",
                        column: x => x.crew_member_id,
                        principalTable: "crew_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "medical_certificates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    crew_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    issued_on = table.Column<DateOnly>(type: "date", nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_medical_certificates", x => x.id);
                    table.CheckConstraint("ck_medical_certificates_dates", "expires_on >= issued_on");
                    table.ForeignKey(
                        name: "fk_medical_certificates_crew_members_crew_member_id",
                        column: x => x.crew_member_id,
                        principalTable: "crew_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "medical_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    crew_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    stage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    clinic_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_medical_requests", x => x.id);
                    table.CheckConstraint("ck_medical_requests_completed_at", "(stage = 'Completed') = (completed_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_medical_requests_clinics_clinic_id",
                        column: x => x.clinic_id,
                        principalTable: "clinics",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_medical_requests_crew_members_crew_member_id",
                        column: x => x.crew_member_id,
                        principalTable: "crew_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_clinic_id",
                table: "appointments",
                column: "clinic_id");

            migrationBuilder.CreateIndex(
                name: "ix_appointments_crew_member_id",
                table: "appointments",
                column: "crew_member_id");

            migrationBuilder.CreateIndex(
                name: "ix_appointments_scheduled_at",
                table: "appointments",
                column: "scheduled_at");

            migrationBuilder.CreateIndex(
                name: "ix_clinics_name",
                table: "clinics",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_crew_members_employee_number",
                table: "crew_members",
                column: "employee_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_crew_members_is_active_readiness",
                table: "crew_members",
                columns: new[] { "is_active", "readiness" });

            migrationBuilder.CreateIndex(
                name: "ix_medical_cases_crew_member_id",
                table: "medical_cases",
                column: "crew_member_id");

            migrationBuilder.CreateIndex(
                name: "ix_medical_cases_resolved_at_due_date",
                table: "medical_cases",
                columns: new[] { "resolved_at", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_medical_certificates_crew_member_id_type",
                table: "medical_certificates",
                columns: new[] { "crew_member_id", "type" });

            migrationBuilder.CreateIndex(
                name: "ix_medical_requests_clinic_id",
                table: "medical_requests",
                column: "clinic_id");

            migrationBuilder.CreateIndex(
                name: "ix_medical_requests_crew_member_id",
                table: "medical_requests",
                column: "crew_member_id");

            migrationBuilder.CreateIndex(
                name: "ix_medical_requests_requested_at",
                table: "medical_requests",
                column: "requested_at");

            migrationBuilder.CreateIndex(
                name: "ix_medical_requests_stage_completed_at",
                table: "medical_requests",
                columns: new[] { "stage", "completed_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "appointments");

            migrationBuilder.DropTable(
                name: "medical_cases");

            migrationBuilder.DropTable(
                name: "medical_certificates");

            migrationBuilder.DropTable(
                name: "medical_requests");

            migrationBuilder.DropTable(
                name: "readiness_snapshots");

            migrationBuilder.DropTable(
                name: "clinics");

            migrationBuilder.DropTable(
                name: "crew_members");
        }
    }
}
