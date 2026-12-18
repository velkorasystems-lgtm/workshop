using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class TraditionalPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "selling_price",
                table: "stock_items",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "customer_own",
                table: "part_purchases",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "selling_price",
                table: "part_purchases",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "stock_item_changes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    item_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    category = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    unit = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    reorder_level = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    selling_price = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    state = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_by = table.Column<long>(type: "bigint", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_by = table.Column<long>(type: "bigint", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_item_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_item_changes_stock_items_item_id",
                        column: x => x.item_id,
                        principalTable: "stock_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_selling_price",
                table: "stock_items",
                sql: "selling_price IS NULL OR selling_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_part_own_not_bought",
                table: "part_purchases",
                sql: "NOT customer_own OR (bill_line_id IS NULL AND selling_price IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_part_selling_price",
                table: "part_purchases",
                sql: "selling_price IS NULL OR selling_price >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_stock_item_changes_item_id",
                table: "stock_item_changes",
                column: "item_id",
                unique: true,
                filter: "state = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stock_item_changes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_selling_price",
                table: "stock_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_part_own_not_bought",
                table: "part_purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_part_selling_price",
                table: "part_purchases");

            migrationBuilder.DropColumn(
                name: "selling_price",
                table: "stock_items");

            migrationBuilder.DropColumn(
                name: "customer_own",
                table: "part_purchases");

            migrationBuilder.DropColumn(
                name: "selling_price",
                table: "part_purchases");
        }
    }
}
