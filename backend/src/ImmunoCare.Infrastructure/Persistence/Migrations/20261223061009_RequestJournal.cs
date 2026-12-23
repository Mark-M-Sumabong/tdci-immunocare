using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequestJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditIntegrityChecks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RecordsChecked = table.Column<long>(type: "bigint", nullable: false),
                    HeadSeq = table.Column<long>(type: "bigint", nullable: false),
                    HeadHash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: true),
                    FailedSeq = table.Column<long>(type: "bigint", nullable: true),
                    FailureKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    RunBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditIntegrityChecks", x => x.Id);
                    table.CheckConstraint("CK_AuditIntegrityChecks_Failure", "(\"Outcome\" = 'Failed') = (\"FailedSeq\" IS NOT NULL AND \"FailureKind\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    ChainSeq = table.Column<long>(type: "bigint", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActionCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Sensitivity = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Parameters = table.Column<string>(type: "jsonb", nullable: false),
                    SearchText = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ActorUserId = table.Column<int>(type: "integer", nullable: true),
                    ActorRoles = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Channel = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    OnBehalfOfKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    OnBehalfOfId = table.Column<int>(type: "integer", nullable: true),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Backfilled = table.Column<bool>(type: "boolean", nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    PrevHash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    Hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestEvents", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestEvents_ChainSeq", "\"ChainSeq\" >= 1");
                    table.CheckConstraint("CK_MedicalRequestEvents_Hashes", "octet_length(\"PrevHash\") = 32 AND octet_length(\"Hash\") = 32");
                    table.CheckConstraint("CK_MedicalRequestEvents_OnBehalfOf", "(\"OnBehalfOfKind\" IS NULL) = (\"OnBehalfOfId\" IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestVersions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Major = table.Column<int>(type: "integer", nullable: false),
                    Minor = table.Column<int>(type: "integer", nullable: false),
                    ChangeKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Fields = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    ActorUserId = table.Column<int>(type: "integer", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Backfilled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestVersions", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestVersions_Number", "\"Major\" >= 1 AND \"Minor\" >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditIntegrityChecks_ClientId_Id",
                table: "AuditIntegrityChecks",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestEvents_ClientId_ChainSeq",
                table: "MedicalRequestEvents",
                columns: new[] { "ClientId", "ChainSeq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestEvents_ClientId_MedicalRequestId_Category",
                table: "MedicalRequestEvents",
                columns: new[] { "ClientId", "MedicalRequestId", "Category", "OccurredAt" },
                descending: new[] { false, false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestEvents_ClientId_MedicalRequestId_OccurredAt_Id",
                table: "MedicalRequestEvents",
                columns: new[] { "ClientId", "MedicalRequestId", "OccurredAt", "Id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestEvents_ClientId_SourceKey",
                table: "MedicalRequestEvents",
                columns: new[] { "ClientId", "SourceKey" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestVersions_ClientId_MedicalRequestId_Major_Minor",
                table: "MedicalRequestVersions",
                columns: new[] { "ClientId", "MedicalRequestId", "Major", "Minor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestVersions_ClientId_MedicalRequestId_SourceKey",
                table: "MedicalRequestVersions",
                columns: new[] { "ClientId", "MedicalRequestId", "SourceKey" },
                unique: true);

            // Append-only (E8, medical-request-audit-communication.md A4): the same trigger as AuditLogs and AccessLogs.
            // The runtime role also loses UPDATE, DELETE and TRUNCATE through --migrate (DatabaseMigrator.AppendOnlyTables);
            // docs/operations/sql/audit-append-only.sql does both for an operator.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_MedicalRequestEvents_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestEvents"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                CREATE TRIGGER "TR_MedicalRequestVersions_AppendOnly" BEFORE UPDATE OR DELETE ON "MedicalRequestVersions"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                CREATE TRIGGER "TR_AuditIntegrityChecks_AppendOnly" BEFORE UPDATE OR DELETE ON "AuditIntegrityChecks"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the tables drops their triggers; the shared function stays (AuditLogging owns it).
            migrationBuilder.DropTable(
                name: "AuditIntegrityChecks");

            migrationBuilder.DropTable(
                name: "MedicalRequestEvents");

            migrationBuilder.DropTable(
                name: "MedicalRequestVersions");
        }
    }
}
