using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class GarageVisit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "amount",
                table: "work_assignments",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "job_no_prefix",
                table: "profile",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "petty_cash_float",
                table: "profile",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "deleted_at",
                table: "jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "deleted_by",
                table: "jobs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "report",
                table: "invoice_lines",
                type: "character varying(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "advisor_id",
                table: "estimates",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "panel_id",
                table: "estimate_lines",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "panel_work",
                table: "estimate_lines",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "purchase_orders",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    order_no = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    supplier_id = table.Column<long>(type: "bigint", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_orders", x => x.id);
                    table.ForeignKey(
                        name: "fk_purchase_orders_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_orders_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_order_lines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    order_id = table.Column<long>(type: "bigint", nullable: false),
                    line_id = table.Column<long>(type: "bigint", nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    price = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_order_lines", x => x.id);
                    table.CheckConstraint("ck_po_line", "quantity > 0 AND price >= 0");
                    table.ForeignKey(
                        name: "fk_purchase_order_lines_estimate_lines_line_id",
                        column: x => x.line_id,
                        principalTable: "estimate_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_order_lines_purchase_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "purchase_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "accounts",
                columns: new[] { "code", "is_system", "name", "type" },
                values: new object[] { 1005, true, "Petty cash", "Asset" });

            migrationBuilder.CreateIndex(
                name: "ix_estimates_advisor_id",
                table: "estimates",
                column: "advisor_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_lines_line_id",
                table: "purchase_order_lines",
                column: "line_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_lines_order_id_line_id",
                table: "purchase_order_lines",
                columns: new[] { "order_id", "line_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_orders_job_id",
                table: "purchase_orders",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_orders_order_no",
                table: "purchase_orders",
                column: "order_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_orders_supplier_id",
                table: "purchase_orders",
                column: "supplier_id");

            migrationBuilder.AddForeignKey(
                name: "fk_estimates_users_advisor_id",
                table: "estimates",
                column: "advisor_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_estimates_users_advisor_id",
                table: "estimates");

            migrationBuilder.DropTable(
                name: "purchase_order_lines");

            migrationBuilder.DropTable(
                name: "purchase_orders");

            migrationBuilder.DropIndex(
                name: "ix_estimates_advisor_id",
                table: "estimates");

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 1005);

            migrationBuilder.DropColumn(
                name: "amount",
                table: "work_assignments");

            migrationBuilder.DropColumn(
                name: "job_no_prefix",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "petty_cash_float",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "deleted_at",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "deleted_by",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "report",
                table: "invoice_lines");

            migrationBuilder.DropColumn(
                name: "advisor_id",
                table: "estimates");

            migrationBuilder.DropColumn(
                name: "panel_id",
                table: "estimate_lines");

            migrationBuilder.DropColumn(
                name: "panel_work",
                table: "estimate_lines");
        }
    }
}
