using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImmunoCare.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Cost &amp; Coverage tab's tables (medical-request-cost-tab.md, C1–C5): clinic price lists, the requests' cost
    /// estimate snapshots and the cost benchmarks; and the coverage policy's name, version, limit and currency (E4).
    /// Existing policies are named after their type, at version 1, with no limit, so nothing changes for them. No demo
    /// prices are written here: they are development seed data (<c>--seed-demo-costs</c>). The estimates of existing
    /// requests are written by the start-up backfill, with the same code as the actions (Q8).
    /// </summary>
    public partial class CostCoverage : Migration
    {
        /// <summary>Names every unnamed policy after its type (<c>CoveragePolicy.DefaultName</c>). Running it again changes nothing.</summary>
        public const string PolicyNamesSql = """
            UPDATE "CoveragePolicies"
            SET "Name" = CASE "CoverageType"
                WHEN 'CompanyCovered' THEN 'Company Covered'
                WHEN 'PartiallyCovered' THEN 'Partially Covered'
                ELSE 'Self Pay' END
            WHERE btrim("Name") = '';
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "CoveragePolicies",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "PHP");

            migrationBuilder.AddColumn<decimal>(
                name: "LimitPerRequest",
                table: "CoveragePolicies",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "CoveragePolicies",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "CoveragePolicies",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Before CK_CoveragePolicies_Name below.
            migrationBuilder.Sql(PolicyNamesSql);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_MedicalPackageInclusions_ClientId_Id",
                table: "MedicalPackageInclusions",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_CoveragePolicies_ClientId_Id",
                table: "CoveragePolicies",
                columns: new[] { "ClientId", "Id" });

            migrationBuilder.CreateTable(
                name: "ClientCostBenchmarks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PurposeId = table.Column<int>(type: "integer", nullable: false),
                    MinAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MaxAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "PHP"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientCostBenchmarks", x => x.Id);
                    table.CheckConstraint("CK_ClientCostBenchmarks_Currency", "\"Currency\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_ClientCostBenchmarks_Range", "\"MinAmount\" >= 0 AND \"MaxAmount\" >= \"MinAmount\"");
                    table.ForeignKey(
                        name: "FK_ClientCostBenchmarks_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClientCostBenchmarks_MedicalRequestPurposes_ClientId_Purpos~",
                        columns: x => new { x.ClientId, x.PurposeId },
                        principalTable: "MedicalRequestPurposes",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClinicPriceListItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: false),
                    ItemCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PackageId = table.Column<int>(type: "integer", nullable: false),
                    InclusionId = table.Column<int>(type: "integer", nullable: true),
                    Price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "PHP"),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicPriceListItems", x => x.Id);
                    table.UniqueConstraint("AK_ClinicPriceListItems_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_ClinicPriceListItems_Currency", "\"Currency\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_ClinicPriceListItems_Dates", "\"EffectiveTo\" IS NULL OR \"EffectiveTo\" > \"EffectiveFrom\"");
                    table.CheckConstraint("CK_ClinicPriceListItems_Kind", "(\"Kind\" = 'Inclusion') = (\"InclusionId\" IS NOT NULL)");
                    table.CheckConstraint("CK_ClinicPriceListItems_Price", "\"Price\" >= 0");
                    table.CheckConstraint("CK_ClinicPriceListItems_Version", "\"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_ClinicPriceListItems_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicPriceListItems_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicPriceListItems_MedicalPackageInclusions_ClientId_Incl~",
                        columns: x => new { x.ClientId, x.InclusionId },
                        principalTable: "MedicalPackageInclusions",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicPriceListItems_MedicalPackages_ClientId_PackageId",
                        columns: x => new { x.ClientId, x.PackageId },
                        principalTable: "MedicalPackages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestCostEstimates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    MedicalRequestId = table.Column<int>(type: "integer", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TakenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TakenBy = table.Column<int>(type: "integer", nullable: true),
                    PricedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ClinicId = table.Column<int>(type: "integer", nullable: true),
                    ClinicName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PackageId = table.Column<int>(type: "integer", nullable: true),
                    CoverageType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    CompanySharePercent = table.Column<int>(type: "integer", nullable: true),
                    CoverageOverriddenFromPolicy = table.Column<bool>(type: "boolean", nullable: false),
                    CoveragePolicyId = table.Column<int>(type: "integer", nullable: true),
                    PolicyName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PolicyVersion = table.Column<int>(type: "integer", nullable: true),
                    LimitPerRequest = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "PHP"),
                    Total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CompanyTotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CrewTotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UnpricedCount = table.Column<int>(type: "integer", nullable: false),
                    FrozenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestCostEstimates", x => x.Id);
                    table.UniqueConstraint("AK_MedicalRequestCostEstimates_ClientId_Id", x => new { x.ClientId, x.Id });
                    table.CheckConstraint("CK_MedicalRequestCostEstimates_CompanySharePercent", "(\"CoverageType\" IS NOT DISTINCT FROM 'PartiallyCovered') = (\"CompanySharePercent\" IS NOT NULL) AND (\"CompanySharePercent\" IS NULL OR \"CompanySharePercent\" BETWEEN 1 AND 99)");
                    table.CheckConstraint("CK_MedicalRequestCostEstimates_Currency", "\"Currency\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_MedicalRequestCostEstimates_Limit", "\"LimitPerRequest\" IS NULL OR \"LimitPerRequest\" >= 0");
                    table.CheckConstraint("CK_MedicalRequestCostEstimates_Sequence", "\"Sequence\" >= 1");
                    table.CheckConstraint("CK_MedicalRequestCostEstimates_Totals", "\"CompanyTotal\" >= 0 AND \"CrewTotal\" >= 0 AND \"Total\" = \"CompanyTotal\" + \"CrewTotal\"");
                    table.CheckConstraint("CK_MedicalRequestCostEstimates_Unpriced", "\"UnpricedCount\" >= 0");
                    table.ForeignKey(
                        name: "FK_MedicalRequestCostEstimates_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCostEstimates_Clinics_ClientId_ClinicId",
                        columns: x => new { x.ClientId, x.ClinicId },
                        principalTable: "Clinics",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCostEstimates_CoveragePolicies_ClientId_Cover~",
                        columns: x => new { x.ClientId, x.CoveragePolicyId },
                        principalTable: "CoveragePolicies",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCostEstimates_MedicalPackages_ClientId_Packag~",
                        columns: x => new { x.ClientId, x.PackageId },
                        principalTable: "MedicalPackages",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCostEstimates_MedicalRequests_ClientId_Medica~",
                        columns: x => new { x.ClientId, x.MedicalRequestId },
                        principalTable: "MedicalRequests",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClinicPriceListItemInclusions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    PriceListItemId = table.Column<int>(type: "integer", nullable: false),
                    InclusionId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicPriceListItemInclusions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClinicPriceListItemInclusions_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicPriceListItemInclusions_ClinicPriceListItems_ClientId~",
                        columns: x => new { x.ClientId, x.PriceListItemId },
                        principalTable: "ClinicPriceListItems",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClinicPriceListItemInclusions_MedicalPackageInclusions_Clie~",
                        columns: x => new { x.ClientId, x.InclusionId },
                        principalTable: "MedicalPackageInclusions",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalRequestCostEstimateItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    EstimateId = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    ItemCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    IsConditional = table.Column<bool>(type: "boolean", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CompanyAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CrewAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PriceListItemId = table.Column<int>(type: "integer", nullable: true),
                    PriceListVersion = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalRequestCostEstimateItems", x => x.Id);
                    table.CheckConstraint("CK_MedicalRequestCostEstimateItems_Position", "\"Position\" >= 1");
                    table.CheckConstraint("CK_MedicalRequestCostEstimateItems_Split", "\"CompanyAmount\" >= 0 AND \"CrewAmount\" >= 0 AND \"Price\" = \"CompanyAmount\" + \"CrewAmount\"");
                    table.ForeignKey(
                        name: "FK_MedicalRequestCostEstimateItems_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalRequestCostEstimateItems_MedicalRequestCostEstimates~",
                        columns: x => new { x.ClientId, x.EstimateId },
                        principalTable: "MedicalRequestCostEstimates",
                        principalColumns: new[] { "ClientId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_CoveragePolicies_Currency",
                table: "CoveragePolicies",
                sql: "\"Currency\" ~ '^[A-Z]{3}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CoveragePolicies_Limit",
                table: "CoveragePolicies",
                sql: "\"LimitPerRequest\" IS NULL OR \"LimitPerRequest\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CoveragePolicies_Name",
                table: "CoveragePolicies",
                sql: "length(btrim(\"Name\")) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CoveragePolicies_Version",
                table: "CoveragePolicies",
                sql: "\"Version\" >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_ClientCostBenchmarks_ClientId_PurposeId",
                table: "ClientCostBenchmarks",
                columns: new[] { "ClientId", "PurposeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPriceListItemInclusions_ClientId_InclusionId",
                table: "ClinicPriceListItemInclusions",
                columns: new[] { "ClientId", "InclusionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPriceListItemInclusions_ClientId_PriceListItemId_Incl~",
                table: "ClinicPriceListItemInclusions",
                columns: new[] { "ClientId", "PriceListItemId", "InclusionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPriceListItems_ClientId_ClinicId_ItemCode_Version",
                table: "ClinicPriceListItems",
                columns: new[] { "ClientId", "ClinicId", "ItemCode", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPriceListItems_ClientId_ClinicId_PackageId",
                table: "ClinicPriceListItems",
                columns: new[] { "ClientId", "ClinicId", "PackageId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPriceListItems_ClientId_InclusionId",
                table: "ClinicPriceListItems",
                columns: new[] { "ClientId", "InclusionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPriceListItems_ClientId_PackageId",
                table: "ClinicPriceListItems",
                columns: new[] { "ClientId", "PackageId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClinicPriceListItems_OpenVersion",
                table: "ClinicPriceListItems",
                columns: new[] { "ClientId", "ClinicId", "ItemCode" },
                unique: true,
                filter: "\"EffectiveTo\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCostEstimateItems_ClientId_EstimateId_Position",
                table: "MedicalRequestCostEstimateItems",
                columns: new[] { "ClientId", "EstimateId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCostEstimates_ClientId_ClinicId",
                table: "MedicalRequestCostEstimates",
                columns: new[] { "ClientId", "ClinicId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCostEstimates_ClientId_CoveragePolicyId",
                table: "MedicalRequestCostEstimates",
                columns: new[] { "ClientId", "CoveragePolicyId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCostEstimates_ClientId_MedicalRequestId_Seque~",
                table: "MedicalRequestCostEstimates",
                columns: new[] { "ClientId", "MedicalRequestId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCostEstimates_ClientId_PackageId",
                table: "MedicalRequestCostEstimates",
                columns: new[] { "ClientId", "PackageId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalRequestCostEstimates_Current",
                table: "MedicalRequestCostEstimates",
                columns: new[] { "ClientId", "MedicalRequestId" },
                unique: true,
                filter: "\"IsCurrent\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClientCostBenchmarks");

            migrationBuilder.DropTable(
                name: "ClinicPriceListItemInclusions");

            migrationBuilder.DropTable(
                name: "MedicalRequestCostEstimateItems");

            migrationBuilder.DropTable(
                name: "ClinicPriceListItems");

            migrationBuilder.DropTable(
                name: "MedicalRequestCostEstimates");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_MedicalPackageInclusions_ClientId_Id",
                table: "MedicalPackageInclusions");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_CoveragePolicies_ClientId_Id",
                table: "CoveragePolicies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CoveragePolicies_Currency",
                table: "CoveragePolicies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CoveragePolicies_Limit",
                table: "CoveragePolicies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CoveragePolicies_Name",
                table: "CoveragePolicies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CoveragePolicies_Version",
                table: "CoveragePolicies");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "CoveragePolicies");

            migrationBuilder.DropColumn(
                name: "LimitPerRequest",
                table: "CoveragePolicies");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "CoveragePolicies");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "CoveragePolicies");
        }
    }
}
