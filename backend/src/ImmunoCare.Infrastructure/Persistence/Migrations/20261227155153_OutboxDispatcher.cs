using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OutboxDispatcher : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutboxMessages_ClientId",
                table: "OutboxMessages");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAttemptAt",
                table: "OutboxMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Outcome",
                table: "OutboxMessages",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OutboxMessageId",
                table: "InAppNotifications",
                type: "integer",
                nullable: true);

            // The backlog (outbox-dispatcher.md, Q3): nothing written before the dispatcher existed is ever sent. The crew
            // messages keep waiting, as they are shown ("Queued"): nothing can deliver them yet.
            migrationBuilder.Sql("""
                UPDATE "OutboxMessages"
                SET "ProcessedAt" = COALESCE("ProcessedAt", now()), "Outcome" = 'Backlog'
                WHERE "ProcessedAt" IS NOT NULL OR "Type" NOT IN ('CrewUpdateRequested', 'CrewReminderRequested');
                """);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_OutboxMessages_ClientId_Id",
                table: "OutboxMessages",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutboxMessages_Finished",
                table: "OutboxMessages",
                sql: "(\"ProcessedAt\" IS NULL) = (\"Outcome\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_OutboxMessageId_UserId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "OutboxMessageId", "UserId" },
                unique: true,
                filter: "\"OutboxMessageId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_InAppNotifications_OutboxMessages_ClientId_OutboxMessageId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "OutboxMessageId" },
                principalTable: "OutboxMessages",
                principalColumns: new[] { "ClientId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Messages already finished stay so: going back must not bring the backlog back.
            // The dispatcher's own notices go: the version before doesn't know their kinds.
            migrationBuilder.Sql("""DELETE FROM "InAppNotifications" WHERE "OutboxMessageId" IS NOT NULL;""");

            migrationBuilder.DropForeignKey(
                name: "FK_InAppNotifications_OutboxMessages_ClientId_OutboxMessageId",
                table: "InAppNotifications");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_OutboxMessages_ClientId_Id",
                table: "OutboxMessages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OutboxMessages_Finished",
                table: "OutboxMessages");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotifications_ClientId_OutboxMessageId_UserId",
                table: "InAppNotifications");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "Outcome",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "OutboxMessageId",
                table: "InAppNotifications");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_ClientId",
                table: "OutboxMessages",
                column: "ClientId");
        }
    }
}
