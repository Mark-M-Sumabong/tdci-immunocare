using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ComplianceReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications");

            migrationBuilder.AddColumn<int>(
                name: "ComplianceShareId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewTaskId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ComplianceShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Scope = table.Column<string>(type: "jsonb", nullable: false),
                    UserIds = table.Column<int[]>(type: "integer[]", nullable: false),
                    SharedBy = table.Column<int>(type: "integer", nullable: false),
                    SharedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplianceShares", x => x.Id);
                    table.UniqueConstraint("AK_ComplianceShares_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ComplianceShares_Users", "cardinality(\"UserIds\") BETWEEN 1 AND 20");
                    table.ForeignKey(
                        name: "FK_ComplianceShares_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComplianceShares_Users_ClientId_SharedBy",
                        columns: x => new { x.ClientId, x.SharedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReviewTasks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Scope = table.Column<string>(type: "jsonb", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ReviewerIds = table.Column<int[]>(type: "integer[]", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ScheduledBy = table.Column<int>(type: "integer", nullable: false),
                    ScheduledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedBy = table.Column<int>(type: "integer", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewTasks", x => x.Id);
                    table.UniqueConstraint("AK_ReviewTasks_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ReviewTasks_Closed", "(\"Status\" = 'Open') = (\"ClosedAt\" IS NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL)");
                    table.CheckConstraint("CK_ReviewTasks_Reviewers", "cardinality(\"ReviewerIds\") BETWEEN 1 AND 10");
                    table.ForeignKey(
                        name: "FK_ReviewTasks_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReviewTasks_Users_ClientId_ClosedBy",
                        columns: x => new { x.ClientId, x.ClosedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReviewTasks_Users_ClientId_ScheduledBy",
                        columns: x => new { x.ClientId, x.ScheduledBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_ComplianceShareId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "ComplianceShareId" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_ReviewTaskId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "ReviewTaskId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications",
                sql: "num_nonnulls(\"MedicalRequestId\", \"RecordUpdateRequestId\", \"MedicalSummaryId\", \"RecordUpdateId\", \"DeploymentClearanceId\", \"ReviewTaskId\", \"ComplianceShareId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceShares_ClientId_SharedBy",
                table: "ComplianceShares",
                columns: new[] { "ClientId", "SharedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_ReviewTasks_ClientId_ClosedBy",
                table: "ReviewTasks",
                columns: new[] { "ClientId", "ClosedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_ReviewTasks_ClientId_IdempotencyKey",
                table: "ReviewTasks",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReviewTasks_ClientId_ScheduledBy",
                table: "ReviewTasks",
                columns: new[] { "ClientId", "ScheduledBy" });

            migrationBuilder.CreateIndex(
                name: "IX_ReviewTasks_ClientId_Type_Status_DueOn",
                table: "ReviewTasks",
                columns: new[] { "ClientId", "Type", "Status", "DueOn" });

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_ComplianceShares_ClientId_ComplianceShar~",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "ComplianceShareId" },
                principalTable: "ComplianceShares",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_ReviewTasks_ClientId_ReviewTaskId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "ReviewTaskId" },
                principalTable: "ReviewTasks",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Notices about what this migration added have no subject without it.
            migrationBuilder.Sql("DELETE FROM \"InAppNotifications\" WHERE \"ReviewTaskId\" IS NOT NULL OR \"ComplianceShareId\" IS NOT NULL;");

            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_ComplianceShares_ClientId_ComplianceShar~",
                table: "InAppNotifications");

            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_ReviewTasks_ClientId_ReviewTaskId",
                table: "InAppNotifications");

            migrationBuilder.DropTable(
                name: "ComplianceShares");

            migrationBuilder.DropTable(
                name: "ReviewTasks");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_ComplianceShareId",
                table: "InAppNotifications");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_ReviewTaskId",
                table: "InAppNotifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "ComplianceShareId",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "ReviewTaskId",
                table: "InAppNotifications");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InAppNotifications_Subject",
                table: "InAppNotifications",
                sql: "num_nonnulls(\"MedicalRequestId\", \"RecordUpdateRequestId\", \"MedicalSummaryId\", \"RecordUpdateId\", \"DeploymentClearanceId\") = 1");
        }
    }
}
