using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AuditLogging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccessLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    UserId = table.Column<int>(type: "integer", nullable: true),
                    Event = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    SubjectType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    SubjectIds = table.Column<int[]>(type: "integer[]", nullable: true),
                    Detail = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    IpAddress = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    TraceId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: true),
                    UserId = table.Column<int>(type: "integer", nullable: true),
                    Action = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    EntityType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    EntityId = table.Column<int>(type: "integer", nullable: false),
                    Changes = table.Column<string>(type: "jsonb", nullable: false),
                    TraceId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                    table.CheckConstraint("CK_AuditLogs_Action", "\"Action\" IN ('Insert', 'Update', 'Delete')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccessLogs_ClientId_Event",
                table: "AccessLogs",
                columns: new[] { "ClientId", "Event" });

            migrationBuilder.CreateIndex(
                name: "IX_AccessLogs_ClientId_Id",
                table: "AccessLogs",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AccessLogs_ClientId_UserId",
                table: "AccessLogs",
                columns: new[] { "ClientId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccessLogs_OccurredAt",
                table: "AccessLogs",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_AccessLogs_SubjectIds",
                table: "AccessLogs",
                column: "SubjectIds")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_ClientId_EntityType_EntityId",
                table: "AuditLogs",
                columns: new[] { "ClientId", "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_ClientId_Id",
                table: "AuditLogs",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_ClientId_UserId",
                table: "AuditLogs",
                columns: new[] { "ClientId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_OccurredAt",
                table: "AuditLogs",
                column: "OccurredAt");

            // Append-only: the database itself refuses to change or delete a log entry, whichever user or tool
            // tries. (TRUNCATE is not a row change; it needs table ownership, which the runtime user will not
            // have once Module 13 separates the migration user from the runtime user.)
            migrationBuilder.Sql("""
                CREATE FUNCTION "PreventLogChange"() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION '% is append-only: entries cannot be changed or deleted.', TG_TABLE_NAME
                        USING ERRCODE = 'insufficient_privilege';
                END
                $$;

                CREATE TRIGGER "TR_AuditLogs_AppendOnly" BEFORE UPDATE OR DELETE ON "AuditLogs"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                CREATE TRIGGER "TR_AccessLogs_AppendOnly" BEFORE UPDATE OR DELETE ON "AccessLogs"
                    FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the tables drops their triggers.
            migrationBuilder.DropTable(
                name: "AccessLogs");

            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.Sql("""DROP FUNCTION "PreventLogChange"();""");
        }
    }
}
