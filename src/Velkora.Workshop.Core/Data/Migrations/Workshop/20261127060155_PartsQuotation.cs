using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class PartsQuotation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo");

            migrationBuilder.AddColumn<string>(
                name: "price_shop",
                table: "revision_decisions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "price_shop_phone",
                table: "revision_decisions",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "part_quotations",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    no = table.Column<int>(type: "integer", nullable: false),
                    sent_on = table.Column<DateOnly>(type: "date", nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_part_quotations", x => x.id);
                    table.CheckConstraint("ck_part_quotation_no", "no > 0");
                    table.ForeignKey(
                        name: "fk_part_quotations_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "part_quotation_lines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    quotation_id = table.Column<long>(type: "bigint", nullable: false),
                    line_id = table.Column<long>(type: "bigint", nullable: false),
                    price = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    reference_shop = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_part_quotation_lines", x => x.id);
                    table.CheckConstraint("ck_part_quotation_price", "price > 0");
                    table.ForeignKey(
                        name: "fk_part_quotation_lines_estimate_lines_line_id",
                        column: x => x.line_id,
                        principalTable: "estimate_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_part_quotation_lines_part_quotations_quotation_id",
                        column: x => x.quotation_id,
                        principalTable: "part_quotations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo",
                sql: "id IN (1, 2, 3, 4)");

            migrationBuilder.CreateIndex(
                name: "ix_part_quotation_lines_line_id",
                table: "part_quotation_lines",
                column: "line_id");

            migrationBuilder.CreateIndex(
                name: "ix_part_quotation_lines_quotation_id_line_id",
                table: "part_quotation_lines",
                columns: new[] { "quotation_id", "line_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_part_quotations_job_id_no",
                table: "part_quotations",
                columns: new[] { "job_id", "no" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "part_quotation_lines");

            migrationBuilder.DropTable(
                name: "part_quotations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo");

            migrationBuilder.DropColumn(
                name: "price_shop",
                table: "revision_decisions");

            migrationBuilder.DropColumn(
                name: "price_shop_phone",
                table: "revision_decisions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo",
                sql: "id IN (1, 2, 3)");
        }
    }
}
