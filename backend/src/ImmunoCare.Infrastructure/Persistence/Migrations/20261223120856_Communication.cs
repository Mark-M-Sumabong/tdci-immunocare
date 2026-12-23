using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Communication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.CreateTable(
                name: "ClinicContacts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicContacts", x => x.Id);
                    table.UniqueConstraint("AK_ClinicContacts_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ClinicContacts_Name", "length(btrim(\"Name\")) > 0");
                    table.ForeignKey(
                        name: "FK_ClinicContacts_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicContacts_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationThreads",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Audience = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Sensitivity = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedBy = table.Column<int>(type: "integer", nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationThreads", x => x.Id);
                    table.UniqueConstraint("AK_CommunicationThreads_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_CommunicationThreads_Closed", "(\"Status\" = 'Closed') = (\"ClosedAt\" IS NOT NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL)");
                    table.CheckConstraint("CK_CommunicationThreads_Subject", "length(btrim(\"Subject\")) > 0");
                    table.ForeignKey(
                        name: "FK_CommunicationThreads_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationThreads_MedicalRequests_ClientId_MedicalReques~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ThreadId = table.Column<int>(type: "integer", nullable: false),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    ActorUserId = table.Column<int>(type: "integer", nullable: false),
                    OnBehalfOfKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    OnBehalfOfId = table.Column<int>(type: "integer", nullable: true),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PostedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RetractedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RetractedBy = table.Column<int>(type: "integer", nullable: true),
                    LooksClinical = table.Column<bool>(type: "boolean", nullable: false),
                    OutboxMessageId = table.Column<int>(type: "integer", nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationMessages", x => x.Id);
                    table.UniqueConstraint("AK_CommunicationMessages_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_CommunicationMessages_Body", "length(btrim(\"Body\")) > 0");
                    table.CheckConstraint("CK_CommunicationMessages_OnBehalfOf", "(\"OnBehalfOfKind\" IS NULL) = (\"OnBehalfOfId\" IS NULL)");
                    table.CheckConstraint("CK_CommunicationMessages_Recorded", "(\"OnBehalfOfKind\" IS NOT NULL) = (\"ReceivedAt\" IS NOT NULL) AND (\"OnBehalfOfKind\" IS NOT NULL) = (\"Source\" IN ('Email', 'Phone', 'InPerson'))");
                    table.CheckConstraint("CK_CommunicationMessages_Retracted", "(\"RetractedAt\" IS NULL) = (\"RetractedBy\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_CommunicationMessages_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMessages_CommunicationThreads_ClientId_ThreadId",
                        columns: x => new { x.ClientId, x.ThreadId },
                        principalTable: "CommunicationThreads",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMessages_Users_ClientId_ActorUserId",
                        columns: x => new { x.ClientId, x.ActorUserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationParticipants",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ThreadId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: true),
                    ContactId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationParticipants", x => x.Id);
                    table.CheckConstraint("CK_CommunicationParticipants_Kind", "(\"Kind\" = 'User') = (\"UserId\" IS NOT NULL) AND (\"Kind\" = 'User') = (\"ContactId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_CommunicationParticipants_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationParticipants_CommunicationThreads_ClientId_Thr~",
                        columns: x => new { x.ClientId, x.ThreadId },
                        principalTable: "CommunicationThreads",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationParticipants_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationMentions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MessageId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationMentions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommunicationMentions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMentions_CommunicationMessages_ClientId_Messag~",
                        columns: x => new { x.ClientId, x.MessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMentions_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationMessageAttachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    MessageId = table.Column<int>(type: "integer", nullable: false),
                    AttachmentId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationMessageAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommunicationMessageAttachments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMessageAttachments_CommunicationMessages_Clien~",
                        columns: x => new { x.ClientId, x.MessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMessageAttachments_MedicalRequestAttachments_C~",
                        columns: x => new { x.ClientId, x.MedicalRequestId, x.AttachmentId },
                        principalTable: "MedicalRequestAttachments",
                        principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMessageAttachments_MedicalRequests_ClientId_Me~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationMessageRevisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MessageId = table.Column<int>(type: "integer", nullable: false),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    RevisedBy = table.Column<int>(type: "integer", nullable: false),
                    RevisedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationMessageRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommunicationMessageRevisions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationMessageRevisions_CommunicationMessages_ClientI~",
                        columns: x => new { x.ClientId, x.MessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationNoteItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    SourceMessageId = table.Column<int>(type: "integer", nullable: true),
                    Sensitivity = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AssigneeUserId = table.Column<int>(type: "integer", nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DoneAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DoneBy = table.Column<int>(type: "integer", nullable: true),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationNoteItems", x => x.Id);
                    table.CheckConstraint("CK_CommunicationNoteItems_Action", "\"Kind\" = 'Action' OR (\"AssigneeUserId\" IS NULL AND \"DueDate\" IS NULL AND \"DoneAt\" IS NULL)");
                    table.CheckConstraint("CK_CommunicationNoteItems_Done", "(\"DoneAt\" IS NULL) = (\"DoneBy\" IS NULL)");
                    table.CheckConstraint("CK_CommunicationNoteItems_Text", "length(btrim(\"Text\")) > 0");
                    table.ForeignKey(
                        name: "FK_CommunicationNoteItems_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationNoteItems_CommunicationMessages_ClientId_Sourc~",
                        columns: x => new { x.ClientId, x.SourceMessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationNoteItems_MedicalRequests_ClientId_MedicalRequ~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationNoteItems_Users_ClientId_AssigneeUserId",
                        columns: x => new { x.ClientId, x.AssigneeUserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationReads",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ThreadId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    LastReadMessageId = table.Column<int>(type: "integer", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationReads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommunicationReads_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationReads_CommunicationMessages_ClientId_LastReadM~",
                        columns: x => new { x.ClientId, x.LastReadMessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationReads_CommunicationThreads_ClientId_ThreadId",
                        columns: x => new { x.ClientId, x.ThreadId },
                        principalTable: "CommunicationThreads",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommunicationReads_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InAppNotifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ThreadId = table.Column<int>(type: "integer", nullable: true),
                    MessageId = table.Column<int>(type: "integer", nullable: true),
                    ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InAppNotifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InAppNotifications_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InAppNotifications_CommunicationMessages_ClientId_MessageId",
                        columns: x => new { x.ClientId, x.MessageId },
                        principalTable: "CommunicationMessages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InAppNotifications_CommunicationThreads_ClientId_ThreadId",
                        columns: x => new { x.ClientId, x.ThreadId },
                        principalTable: "CommunicationThreads",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InAppNotifications_MedicalRequests_ClientId_MedicalRequestId",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InAppNotifications_Users_ClientId_UserId",
                        columns: x => new { x.ClientId, x.UserId },
                        principalTable: "Users",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling', 'medical-examination', 'results-clearance', 'communication')");

            migrationBuilder.CreateIndex(
                name: "IX_ClinicContacts_ClientId_ClinicId_Name",
                table: "ClinicContacts",
                columns: new[] { "ClientId", "ClinicId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMentions_ClientId_MessageId_UserId",
                table: "CommunicationMentions",
                columns: new[] { "ClientId", "MessageId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMentions_ClientId_UserId",
                table: "CommunicationMentions",
                columns: new[] { "ClientId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessageAttachments_ClientId_AttachmentId",
                table: "CommunicationMessageAttachments",
                columns: new[] { "ClientId", "AttachmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessageAttachments_ClientId_MedicalRequestId_A~",
                table: "CommunicationMessageAttachments",
                columns: new[] { "ClientId", "MedicalRequestId", "AttachmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessageAttachments_ClientId_MessageId",
                table: "CommunicationMessageAttachments",
                columns: new[] { "ClientId", "MessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessageRevisions_ClientId_MessageId",
                table: "CommunicationMessageRevisions",
                columns: new[] { "ClientId", "MessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessages_ClientId_ActorUserId",
                table: "CommunicationMessages",
                columns: new[] { "ClientId", "ActorUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessages_ClientId_ThreadId_CreatedAt",
                table: "CommunicationMessages",
                columns: new[] { "ClientId", "ThreadId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessages_ClientId_ThreadId_Id",
                table: "CommunicationMessages",
                columns: new[] { "ClientId", "ThreadId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationMessages_IdempotencyKey",
                table: "CommunicationMessages",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationNoteItems_ClientId_AssigneeUserId",
                table: "CommunicationNoteItems",
                columns: new[] { "ClientId", "AssigneeUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationNoteItems_ClientId_MedicalRequestId_Kind_Creat~",
                table: "CommunicationNoteItems",
                columns: new[] { "ClientId", "MedicalRequestId", "Kind", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationNoteItems_ClientId_SourceMessageId",
                table: "CommunicationNoteItems",
                columns: new[] { "ClientId", "SourceMessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationNoteItems_IdempotencyKey",
                table: "CommunicationNoteItems",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationParticipants_ClientId_UserId",
                table: "CommunicationParticipants",
                columns: new[] { "ClientId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationParticipants_Contact",
                table: "CommunicationParticipants",
                columns: new[] { "ClientId", "ThreadId", "Kind", "ContactId" },
                unique: true,
                filter: "\"ContactId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationParticipants_User",
                table: "CommunicationParticipants",
                columns: new[] { "ClientId", "ThreadId", "UserId" },
                unique: true,
                filter: "\"UserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationReads_ClientId_LastReadMessageId",
                table: "CommunicationReads",
                columns: new[] { "ClientId", "LastReadMessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationReads_ClientId_ThreadId",
                table: "CommunicationReads",
                columns: new[] { "ClientId", "ThreadId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationReads_ClientId_UserId_ThreadId",
                table: "CommunicationReads",
                columns: new[] { "ClientId", "UserId", "ThreadId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationThreads_ClientId_MedicalRequestId_CreatedAt",
                table: "CommunicationThreads",
                columns: new[] { "ClientId", "MedicalRequestId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationThreads_IdempotencyKey",
                table: "CommunicationThreads",
                columns: new[] { "ClientId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_MedicalRequestId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "MedicalRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_MessageId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "MessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_ThreadId",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "ThreadId" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_ClientId_UserId_MedicalRequestId_Created~",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "UserId", "MedicalRequestId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotifications_Unread",
                table: "InAppNotifications",
                columns: new[] { "ClientId", "UserId", "CreatedAt" },
                filter: "\"ReadAt\" IS NULL");

            // B4: a message's earlier texts are append-only, with the same trigger as the other log tables. Retracting
            // keeps the body, and nothing deletes a message, so its history stays complete.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_CommunicationMessageRevisions_AppendOnly" BEFORE UPDATE OR DELETE ON "CommunicationMessageRevisions"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the tables drops the revisions trigger; the shared function stays (AuditLogging owns it). Going
            // down fails on the Stage check if a message file was uploaded: remove those files first, deliberately.
            migrationBuilder.DropTable(
                name: "ClinicContacts");

            migrationBuilder.DropTable(
                name: "CommunicationMentions");

            migrationBuilder.DropTable(
                name: "CommunicationMessageAttachments");

            migrationBuilder.DropTable(
                name: "CommunicationMessageRevisions");

            migrationBuilder.DropTable(
                name: "CommunicationNoteItems");

            migrationBuilder.DropTable(
                name: "CommunicationParticipants");

            migrationBuilder.DropTable(
                name: "CommunicationReads");

            migrationBuilder.DropTable(
                name: "InAppNotifications");

            migrationBuilder.DropTable(
                name: "CommunicationMessages");

            migrationBuilder.DropTable(
                name: "CommunicationThreads");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Stage",
                table: "MedicalRequestAttachments",
                sql: "\"Stage\" IN ('request-creation', 'clinic-scheduling', 'medical-examination', 'results-clearance')");
        }
    }
}
