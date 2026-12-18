using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocumentVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FlagState",
                table: "Vessels",
                type: "character(2)",
                fixedLength: true,
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Condition",
                table: "PackageRequiredDocumentTypes",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Level",
                table: "PackageRequiredDocumentTypes",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Required");

            migrationBuilder.AddColumn<string>(
                name: "RejectionReasonCode",
                table: "MedicalRequestAttachments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReplacesAttachmentId",
                table: "MedicalRequestAttachments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "MedicalRequestAttachments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                table: "MedicalRequestAttachments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedBy",
                table: "MedicalRequestAttachments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "VerificationBackfilled",
                table: "MedicalRequestAttachments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "VerificationStatus",
                table: "MedicalRequestAttachments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DocumentRejectionReasons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentRejectionReasons", x => x.Id);
                    table.CheckConstraint("CK_DocumentRejectionReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
                    table.ForeignKey(
                        name: "FK_DocumentRejectionReasons_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestDocumentRequirements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    DocumentTypeId = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Condition = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Evaluation = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    OverrideApplies = table.Column<bool>(type: "boolean", nullable: true),
                    OverrideReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    OverrideBy = table.Column<int>(type: "integer", nullable: true),
                    OverrideAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Backfilled = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestDocumentRequirements", x => x.Id);
                    table.UniqueConstraint("AK_MedicalRequestDocumentRequirements_ClientId_MedicalRequestI~", x => new { x.ClientId, x.MedicalRequestId, x.Id });
                    table.CheckConstraint("CK_MedicalRequestDocumentRequirements_Evaluation", "\"Level\" = 'Conditional' OR \"Evaluation\" = 'Applies'");
                    table.CheckConstraint("CK_MedicalRequestDocumentRequirements_Override", "(\"OverrideApplies\" IS NULL) = (\"OverrideReason\" IS NULL) AND (\"OverrideApplies\" IS NULL) = (\"OverrideAt\" IS NULL) AND (\"OverrideApplies\" IS NULL OR \"Level\" = 'Conditional')");
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentRequirements_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentRequirements_DocumentTypes_ClientId_D~",
                        columns: x => new { x.ClientId, x.DocumentTypeId },
                        principalTable: "DocumentTypes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentRequirements_MedicalRequests_ClientId~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestDocumentReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AttachmentId = table.Column<int>(type: "integer", nullable: true),
                    NewAttachmentId = table.Column<int>(type: "integer", nullable: true),
                    RequirementId = table.Column<int>(type: "integer", nullable: true),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ActedBy = table.Column<int>(type: "integer", nullable: false),
                    ActedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestDocumentReviews", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestDocumentReviews_Target", "(\"Action\" IN ('Verified', 'Rejected') AND \"AttachmentId\" IS NOT NULL AND \"NewAttachmentId\" IS NULL AND \"RequirementId\" IS NULL) OR (\"Action\" = 'Replaced' AND \"AttachmentId\" IS NOT NULL AND \"NewAttachmentId\" IS NOT NULL AND \"RequirementId\" IS NULL) OR (\"Action\" = 'ApplicabilitySet' AND \"AttachmentId\" IS NULL AND \"NewAttachmentId\" IS NULL AND \"RequirementId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentReviews_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentReviews_MedicalRequestAttachments_Cli~",
                        columns: x => new { x.ClientId, x.MedicalRequestId, x.AttachmentId },
                        principalTable: "MedicalRequestAttachments",
                        principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentReviews_MedicalRequestAttachments_Cl~1",
                        columns: x => new { x.ClientId, x.MedicalRequestId, x.NewAttachmentId },
                        principalTable: "MedicalRequestAttachments",
                        principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentReviews_MedicalRequestDocumentRequire~",
                        columns: x => new { x.ClientId, x.MedicalRequestId, x.RequirementId },
                        principalTable: "MedicalRequestDocumentRequirements",
                        principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestDocumentReviews_MedicalRequests_ClientId_Medi~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Vessels_FlagState",
                table: "Vessels",
                sql: "\"FlagState\" IS NULL OR \"FlagState\" ~ '^[A-Z]{2}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PackageRequiredDocumentTypes_Condition",
                table: "PackageRequiredDocumentTypes",
                sql: "\"Condition\" IS NULL OR \"Level\" = 'Conditional'");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestAttachments_Replaces",
                table: "MedicalRequestAttachments",
                columns: new[] { "ClientId", "MedicalRequestId", "ReplacesAttachmentId" },
                unique: true,
                filter: "\"ReplacesAttachmentId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Rejection",
                table: "MedicalRequestAttachments",
                sql: "(\"RejectionReasonCode\" IS NOT NULL) = (\"VerificationStatus\" IS NOT DISTINCT FROM 'Rejected')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Review",
                table: "MedicalRequestAttachments",
                sql: "\"VerificationStatus\" IS NULL OR \"Stage\" = 'request-creation'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MedicalRequestAttachments_Reviewed",
                table: "MedicalRequestAttachments",
                sql: "(\"ReviewedAt\" IS NULL) = (\"ReviewedBy\" IS NULL) AND (\"ReviewedAt\" IS NULL OR \"VerificationStatus\" IN ('Verified', 'Rejected')) AND (\"VerificationStatus\" IS DISTINCT FROM 'Rejected' OR \"ReviewedAt\" IS NOT NULL) AND (\"VerificationStatus\" IS DISTINCT FROM 'Verified' OR \"ReviewedAt\" IS NOT NULL OR \"VerificationBackfilled\")");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentRejectionReasons_ClientId_Code",
                table: "DocumentRejectionReasons",
                columns: new[] { "ClientId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDocumentRequirements_ClientId_DocumentTypeId",
                table: "MedicalRequestDocumentRequirements",
                columns: new[] { "ClientId", "DocumentTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDocumentRequirements_ClientId_MedicalRequestI~",
                table: "MedicalRequestDocumentRequirements",
                columns: new[] { "ClientId", "MedicalRequestId", "DocumentTypeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDocumentReviews_ClientId_MedicalRequestId_Act~",
                table: "MedicalRequestDocumentReviews",
                columns: new[] { "ClientId", "MedicalRequestId", "ActedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDocumentReviews_ClientId_MedicalRequestId_Att~",
                table: "MedicalRequestDocumentReviews",
                columns: new[] { "ClientId", "MedicalRequestId", "AttachmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDocumentReviews_ClientId_MedicalRequestId_New~",
                table: "MedicalRequestDocumentReviews",
                columns: new[] { "ClientId", "MedicalRequestId", "NewAttachmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDocumentReviews_ClientId_MedicalRequestId_Req~",
                table: "MedicalRequestDocumentReviews",
                columns: new[] { "ClientId", "MedicalRequestId", "RequirementId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestDocumentReviews_IdempotencyKey",
                table: "MedicalRequestDocumentReviews",
                columns: new[] { "ClientId", "MedicalRequestId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalRequestAttachments_MedicalRequestAttachments_ClientI~",
                table: "MedicalRequestAttachments",
                columns: new[] { "ClientId", "MedicalRequestId", "ReplacesAttachmentId" },
                principalTable: "MedicalRequestAttachments",
                principalColumns: new[] { "ClientId", "MedicalRequestId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MedicalRequestAttachments_MedicalRequestAttachments_ClientI~",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropTable(
                name: "DocumentRejectionReasons");

            migrationBuilder.DropTable(
                name: "MedicalRequestDocumentReviews");

            migrationBuilder.DropTable(
                name: "MedicalRequestDocumentRequirements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Vessels_FlagState",
                table: "Vessels");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PackageRequiredDocumentTypes_Condition",
                table: "PackageRequiredDocumentTypes");

            migrationBuilder.DropIndex(
                name: "IX_MedicalRequestAttachments_Replaces",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Rejection",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Review",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MedicalRequestAttachments_Reviewed",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "FlagState",
                table: "Vessels");

            migrationBuilder.DropColumn(
                name: "Condition",
                table: "PackageRequiredDocumentTypes");

            migrationBuilder.DropColumn(
                name: "Level",
                table: "PackageRequiredDocumentTypes");

            migrationBuilder.DropColumn(
                name: "RejectionReasonCode",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "ReplacesAttachmentId",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "ReviewedBy",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "VerificationBackfilled",
                table: "MedicalRequestAttachments");

            migrationBuilder.DropColumn(
                name: "VerificationStatus",
                table: "MedicalRequestAttachments");
        }
    }
}
