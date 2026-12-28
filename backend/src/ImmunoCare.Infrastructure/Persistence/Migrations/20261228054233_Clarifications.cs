using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Clarifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "CommunicationThreads",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "General");

            migrationBuilder.CreateTable(
                name: "RequestClarifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    RequestedBy = table.Column<int>(type: "integer", nullable: false),
                    DraftMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DraftAttachmentIds = table.Column<List<int>>(type: "integer[]", nullable: false),
                    DraftCrewUpdate = table.Column<bool>(type: "boolean", nullable: false),
                    ThreadId = table.Column<int>(type: "integer", nullable: true),
                    MessageId = table.Column<int>(type: "integer", nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AnsweredBy = table.Column<int>(type: "integer", nullable: true),
                    AnswerMessageId = table.Column<int>(type: "integer", nullable: true),
                    AnsweredWithRevision = table.Column<bool>(type: "boolean", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedBy = table.Column<int>(type: "integer", nullable: true),
                    EndReason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    AnswerIdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    WithdrawIdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestClarifications", x => x.Id);
                    table.UniqueConstraint("AK_RequestClarifications_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_RequestClarifications_Answered", "(\"AnsweredAt\" IS NULL) = (\"AnsweredBy\" IS NULL) AND (\"Status\" <> 'Answered' OR \"AnsweredAt\" IS NOT NULL) AND (\"Status\" NOT IN ('Draft', 'Open', 'Withdrawn') OR \"AnsweredAt\" IS NULL) AND (\"AnsweredAt\" IS NULL OR \"AnswerMessageId\" IS NOT NULL OR \"AnsweredWithRevision\")");
                    table.CheckConstraint("CK_RequestClarifications_DraftMessage", "\"Status\" = 'Draft' OR \"DraftMessage\" IS NULL");
                    table.CheckConstraint("CK_RequestClarifications_Ended", "(\"Status\" IN ('Closed', 'Withdrawn')) = (\"EndedAt\" IS NOT NULL) AND (\"Status\" = 'Closed') = (\"EndReason\" IS NOT NULL)");
                    table.CheckConstraint("CK_RequestClarifications_Sent", "(\"Status\" = 'Draft') = (\"SentAt\" IS NULL) AND (\"SentAt\" IS NULL) = (\"DueAt\" IS NULL) AND (\"SentAt\" IS NULL) = (\"ThreadId\" IS NULL) AND (\"SentAt\" IS NULL) = (\"MessageId\" IS NULL) AND (\"SentAt\" IS NULL) = (\"Round\" = 0) AND (\"SentAt\" IS NULL OR \"ReasonCode\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_RequestClarifications_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarifications_CommunicationMessages_ClientId_Answer~",
                        columns: x => new { x.ClientId, x.AnswerMessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarifications_CommunicationMessages_ClientId_Messag~",
                        columns: x => new { x.ClientId, x.MessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarifications_CommunicationThreads_ClientId_ThreadId",
                        columns: x => new { x.ClientId, x.ThreadId },
                        principalTable: "CommunicationThreads",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarifications_MedicalRequests_ClientId_MedicalReque~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarifications_Users_ClientId_AnsweredBy",
                        columns: x => new { x.ClientId, x.AnsweredBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarifications_Users_ClientId_EndedBy",
                        columns: x => new { x.ClientId, x.EndedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarifications_Users_ClientId_RequestedBy",
                        columns: x => new { x.ClientId, x.RequestedBy },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequestClarificationRecipients",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClarificationId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestClarificationRecipients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RequestClarificationRecipients_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestClarificationRecipients_RequestClarifications_Client~",
                        columns: x => new { x.ClientId, x.ClarificationId },
                        principalTable: "RequestClarifications",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RequestClarificationRecipients_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarificationRecipients_ClientId_ClarificationId_Use~",
                table: "RequestClarificationRecipients",
                columns: new[] { "ClientId", "ClarificationId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarificationRecipients_ClientId_UserId",
                table: "RequestClarificationRecipients",
                columns: new[] { "ClientId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_Active",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "Status" },
                filter: "\"Status\" IN ('Draft', 'Open', 'Answered')");

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_ClientId_AnsweredBy",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "AnsweredBy" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_ClientId_AnswerMessageId",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "AnswerMessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_ClientId_EndedBy",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "EndedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_ClientId_MedicalRequestId_SentAt",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "MedicalRequestId", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_ClientId_MessageId",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "MessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_ClientId_RequestedBy",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "RequestedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_ClientId_ThreadId",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "ThreadId" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_IdempotencyKey",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "MedicalRequestId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_OneDraft",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "MedicalRequestId", "RequestedBy" },
                unique: true,
                filter: "\"Status\" = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "IX_RequestClarifications_OneOpen",
                table: "RequestClarifications",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true,
                filter: "\"Status\" = 'Open'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before knows neither these notices nor this reason list. The conversations stay, as ordinary ones,
            // and so do the audit rows, which are append-only.
            migrationBuilder.Sql("""DELETE FROM "InAppNotifications" WHERE "Kind" IN ('ClarificationRequested', 'ClarificationAnswered', 'ClarificationWithdrawn');""");
            migrationBuilder.Sql("""DELETE FROM "ChangeReasons" WHERE "Set" = 'Clarification';""");

            migrationBuilder.DropTable(
                name: "RequestClarificationRecipients");

            migrationBuilder.DropTable(
                name: "RequestClarifications");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "CommunicationThreads");
        }
    }
}
