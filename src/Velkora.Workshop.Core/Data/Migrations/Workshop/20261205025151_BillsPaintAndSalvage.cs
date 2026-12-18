using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class BillsPaintAndSalvage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "paint_rate_per_panel",
                table: "profile",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 2500m);

            migrationBuilder.AddColumn<long>(
                name: "claim_estimate_id",
                table: "labour_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "employee_id",
                table: "labour_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "paint_rate_per_panel",
                table: "jobs",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "estimate_lines",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "paint_panel_counts",
                columns: table => new
                {
                    line_id = table.Column<long>(type: "bigint", nullable: false),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    panels = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paint_panel_counts", x => x.line_id);
                    table.CheckConstraint("ck_paint_panels", "panels >= 0 AND panels <= 10");
                    table.ForeignKey(
                        name: "fk_paint_panel_counts_estimate_lines_line_id",
                        column: x => x.line_id,
                        principalTable: "estimate_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_paint_panel_counts_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "salvage_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    description = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    job_id = table.Column<long>(type: "bigint", nullable: true),
                    line_id = table.Column<long>(type: "bigint", nullable: true),
                    note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    sale_price = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    buyer = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    paid_by = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    closed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    close_note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by = table.Column<long>(type: "bigint", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salvage_items", x => x.id);
                    table.CheckConstraint("ck_salvage_closed", "(status = 'InStock') = (closed_on IS NULL)");
                    table.CheckConstraint("ck_salvage_sale", "(status = 'Sold') = (sale_price IS NOT NULL AND sale_price > 0 AND paid_by IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_salvage_items_estimate_lines_line_id",
                        column: x => x.line_id,
                        principalTable: "estimate_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_salvage_items_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "accounts",
                columns: new[] { "code", "is_system", "name", "type" },
                values: new object[] { 4300, true, "Salvage parts sold", "Income" });

            migrationBuilder.CreateIndex(
                name: "ix_labour_lines_claim_estimate_id",
                table: "labour_lines",
                column: "claim_estimate_id");

            migrationBuilder.CreateIndex(
                name: "ix_labour_lines_employee_id",
                table: "labour_lines",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_paint_panel_counts_job_id",
                table: "paint_panel_counts",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_salvage_items_job_id",
                table: "salvage_items",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_salvage_items_line_id",
                table: "salvage_items",
                column: "line_id");

            migrationBuilder.CreateIndex(
                name: "ix_salvage_items_status",
                table: "salvage_items",
                column: "status");

            migrationBuilder.AddForeignKey(
                name: "fk_labour_lines_employees_employee_id",
                table: "labour_lines",
                column: "employee_id",
                principalTable: "employees",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_labour_lines_estimates_claim_estimate_id",
                table: "labour_lines",
                column: "claim_estimate_id",
                principalTable: "estimates",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_labour_lines_employees_employee_id",
                table: "labour_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_labour_lines_estimates_claim_estimate_id",
                table: "labour_lines");

            migrationBuilder.DropTable(
                name: "paint_panel_counts");

            migrationBuilder.DropTable(
                name: "salvage_items");

            migrationBuilder.DropIndex(
                name: "ix_labour_lines_claim_estimate_id",
                table: "labour_lines");

            migrationBuilder.DropIndex(
                name: "ix_labour_lines_employee_id",
                table: "labour_lines");

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 4300);

            migrationBuilder.DropColumn(
                name: "paint_rate_per_panel",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "claim_estimate_id",
                table: "labour_lines");

            migrationBuilder.DropColumn(
                name: "employee_id",
                table: "labour_lines");

            migrationBuilder.DropColumn(
                name: "paint_rate_per_panel",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "estimate_lines");
        }
    }
}
