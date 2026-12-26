using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequestTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_RequestingUnitId",
                table: "MedicalRequests");

            migrationBuilder.CreateTable(
                name: "MedicalRequestAssignments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    AssigneeUserId = table.Column<int>(type: "integer", nullable: false),
                    AssignedBy = table.Column<int>(type: "integer", nullable: false),
                    AssignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedBy = table.Column<int>(type: "integer", nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    EndedIdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestAssignments", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestAssignments_Ended", "(\"EndedAt\" IS NULL) = (\"EndedBy\" IS NULL) AND (\"EndedAt\" IS NULL) = (\"EndedIdempotencyKey\" IS NULL) AND (\"EndedAt\" IS NULL OR \"EndedAt\" >= \"AssignedAt\")");
                    table.ForeignKey(
                        name: "FK_MedicalRequestAssignments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestAssignments_MedicalRequests_ClientId_MedicalR~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestAssignments_Users_ClientId_AssigneeUserId",
                        columns: x => new { x.ClientId, x.AssigneeUserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestCrewReminders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Template = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    MessageId = table.Column<int>(type: "integer", nullable: false),
                    SentBy = table.Column<int>(type: "integer", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestCrewReminders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCrewReminders_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCrewReminders_CommunicationMessages_ClientId_~",
                        columns: x => new { x.ClientId, x.MessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCrewReminders_MedicalRequests_ClientId_Medica~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestLinks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    FromRequestId = table.Column<int>(type: "integer", nullable: false),
                    ToRequestId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RemovedBy = table.Column<int>(type: "integer", nullable: true),
                    RemovedIdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestLinks", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestLinks_NotItself", "\"FromRequestId\" <> \"ToRequestId\"");
                    table.CheckConstraint("CK_MedicalRequestLinks_Removed", "(\"RemovedAt\" IS NULL) = (\"RemovedBy\" IS NULL) AND (\"RemovedAt\" IS NULL) = (\"RemovedIdempotencyKey\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_MedicalRequestLinks_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestLinks_MedicalRequests_ClientId_FromRequestId",
                        columns: x => new { x.ClientId, x.FromRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestLinks_MedicalRequests_ClientId_ToRequestId",
                        columns: x => new { x.ClientId, x.ToRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequestingUnitMembers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    RequestingUnitId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestingUnitMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RequestingUnitMembers_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestingUnitMembers_RequestingUnits_ClientId_RequestingUn~",
                        columns: x => new { x.ClientId, x.RequestingUnitId },
                        principalTable: "RequestingUnits",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestingUnitMembers_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_RequestingUnitId_RequestedAt",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "RequestingUnitId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAssignments_Assignee",
                table: "MedicalRequestAssignments",
                columns: new[] { "ClientId", "AssigneeUserId", "MedicalRequestId" },
                filter: "\"EndedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAssignments_ClientId_EndedIdempotencyKey",
                table: "MedicalRequestAssignments",
                columns: new[] { "ClientId", "EndedIdempotencyKey" },
                unique: true,
                filter: "\"EndedIdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAssignments_ClientId_IdempotencyKey",
                table: "MedicalRequestAssignments",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAssignments_ClientId_MedicalRequestId_Assigne~",
                table: "MedicalRequestAssignments",
                columns: new[] { "ClientId", "MedicalRequestId", "AssignedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAssignments_Open",
                table: "MedicalRequestAssignments",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true,
                filter: "\"EndedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCrewReminders_ClientId_IdempotencyKey",
                table: "MedicalRequestCrewReminders",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCrewReminders_ClientId_MedicalRequestId_SentAt",
                table: "MedicalRequestCrewReminders",
                columns: new[] { "ClientId", "MedicalRequestId", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCrewReminders_ClientId_MessageId",
                table: "MedicalRequestCrewReminders",
                columns: new[] { "ClientId", "MessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestLinks_ClientId_FromRequestId",
                table: "MedicalRequestLinks",
                columns: new[] { "ClientId", "FromRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestLinks_ClientId_IdempotencyKey",
                table: "MedicalRequestLinks",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestLinks_ClientId_ToRequestId",
                table: "MedicalRequestLinks",
                columns: new[] { "ClientId", "ToRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestingUnitMembers_ClientId_RequestingUnitId",
                table: "RequestingUnitMembers",
                columns: new[] { "ClientId", "RequestingUnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestingUnitMembers_ClientId_UserId_RequestingUnitId",
                table: "RequestingUnitMembers",
                columns: new[] { "ClientId", "UserId", "RequestingUnitId" },
                unique: true);

            // Two indexes on expressions, which EF can't describe (medical-request-tracking.md, decisions 3 and 8).
            // One active link per pair of requests, whichever of the two it was made from.
            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX "IX_MedicalRequestLinks_ActivePair" ON "MedicalRequestLinks"
                    ("ClientId", LEAST("FromRequestId", "ToRequestId"), GREATEST("FromRequestId", "ToRequestId"))
                    WHERE "RemovedAt" IS NULL;
                """);

            // Finding a request by the clinic's reference, whatever its case.
            migrationBuilder.Sql("""
                CREATE INDEX "IX_MedicalRequests_ScheduleReference_Lower" ON "MedicalRequests"
                    ("ClientId", lower("ScheduleReference")) WHERE "ScheduleReference" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP INDEX "IX_MedicalRequests_ScheduleReference_Lower";""");

            migrationBuilder.DropTable(
                name: "MedicalRequestAssignments");

            migrationBuilder.DropTable(
                name: "MedicalRequestCrewReminders");

            migrationBuilder.DropTable(
                name: "MedicalRequestLinks");

            migrationBuilder.DropTable(
                name: "RequestingUnitMembers");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequests_ClientId_RequestingUnitId_RequestedAt",
                table: "MedicalRequests");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequests_ClientId_RequestingUnitId",
                table: "MedicalRequests",
                columns: new[] { "ClientId", "RequestingUnitId" });
        }
    }
}
