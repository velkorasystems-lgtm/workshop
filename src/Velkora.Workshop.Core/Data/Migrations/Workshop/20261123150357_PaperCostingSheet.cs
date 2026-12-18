using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class PaperCostingSheet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Painter rates were per body type; they are now per panel and the workshop manager sets them again.
            migrationBuilder.Sql("DELETE FROM panel_rates;");

            migrationBuilder.DropPrimaryKey(
                name: "pk_panel_rates",
                table: "panel_rates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_panel_rate",
                table: "panel_rates");

            migrationBuilder.RenameTable(
                name: "panel_rates",
                newName: "panel_type_rates");

            migrationBuilder.RenameColumn(
                name: "handover_note",
                table: "costing_sheets",
                newName: "note");

            migrationBuilder.RenameColumn(
                name: "handed_over_by",
                table: "costing_sheets",
                newName: "entered_by");

            migrationBuilder.RenameColumn(
                name: "handed_over_at",
                table: "costing_sheets",
                newName: "entered_at");

            migrationBuilder.RenameColumn(
                name: "rate_per_panel",
                table: "panel_type_rates",
                newName: "touch_up_rate");

            migrationBuilder.RenameColumn(
                name: "body_type",
                table: "panel_type_rates",
                newName: "panel_type");

            migrationBuilder.AddColumn<string>(
                name: "booth_line_up",
                table: "work_sections",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "jig_mounting",
                table: "work_sections",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "repaint_of_job_id",
                table: "jobs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "signed_by_store_keeper",
                table: "costing_sheets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "signed_by_workshop_manager",
                table: "costing_sheets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "paint_rate",
                table: "panel_type_rates",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddPrimaryKey(
                name: "pk_panel_type_rates",
                table: "panel_type_rates",
                column: "panel_type");

            migrationBuilder.CreateTable(
                name: "cost_sheet_rows",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    part = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    detail = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    stock_item_id = table.Column<long>(type: "bigint", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_sheet_rows", x => x.id);
                    table.CheckConstraint("ck_cost_row_stock", "kind = 'Stock' OR stock_item_id IS NULL");
                    table.ForeignKey(
                        name: "fk_cost_sheet_rows_stock_items_stock_item_id",
                        column: x => x.stock_item_id,
                        principalTable: "stock_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "labour_lines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    section = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_labour_lines", x => x.id);
                    table.CheckConstraint("ck_labour_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_labour_lines_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cost_sheet_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    row_id = table.Column<long>(type: "bigint", nullable: true),
                    part = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    stock_item_id = table.Column<long>(type: "bigint", nullable: true),
                    colour_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    supplier_id = table.Column<long>(type: "bigint", nullable: true),
                    bill_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    terms = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    note = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_sheet_entries", x => x.id);
                    table.CheckConstraint("ck_cost_entry_amount", "amount IS NULL OR amount > 0");
                    table.CheckConstraint("ck_cost_entry_qty", "quantity >= 0");
                    table.ForeignKey(
                        name: "fk_cost_sheet_entries_cost_sheet_rows_row_id",
                        column: x => x.row_id,
                        principalTable: "cost_sheet_rows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cost_sheet_entries_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cost_sheet_entries_stock_items_stock_item_id",
                        column: x => x.stock_item_id,
                        principalTable: "stock_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cost_sheet_entries_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "cost_sheet_rows",
                columns: new[] { "id", "detail", "is_active", "kind", "label", "part", "sort_order", "stock_item_id" },
                values: new object[,]
                {
                    { 1L, "", true, "Stock", "Cataloy (local)", "Paint", 10, null },
                    { 2L, "", true, "Stock", "Cataloy (import)", "Paint", 20, null },
                    { 3L, "60", true, "Stock", "Sanding papers", "Paint", 30, null },
                    { 4L, "80", true, "Stock", "Sanding papers", "Paint", 40, null },
                    { 5L, "120", true, "Stock", "Sanding papers", "Paint", 50, null },
                    { 6L, "180", true, "Stock", "Sanding papers", "Paint", 60, null },
                    { 7L, "320", true, "Stock", "Sanding papers", "Paint", 70, null },
                    { 8L, "400", true, "Stock", "Sanding papers", "Paint", 80, null },
                    { 9L, "600", true, "Stock", "Sanding papers", "Paint", 90, null },
                    { 10L, "800", true, "Stock", "Sanding papers", "Paint", 100, null },
                    { 11L, "1200", true, "Stock", "Sanding papers", "Paint", 110, null },
                    { 12L, "1500", true, "Stock", "Sanding papers", "Paint", 120, null },
                    { 13L, "3M 2000", true, "Stock", "Sanding papers", "Paint", 130, null },
                    { 14L, "3M 2500", true, "Stock", "Sanding papers", "Paint", 140, null },
                    { 15L, "40 / 60", true, "Stock", "Sanding disc", "Paint", 150, null },
                    { 16L, "80 / 120", true, "Stock", "Sanding disc", "Paint", 160, null },
                    { 17L, "180 / 320", true, "Stock", "Sanding disc", "Paint", 170, null },
                    { 18L, "", true, "Stock", "2K filler", "Paint", 180, null },
                    { 19L, "", true, "Stock", "2K thinner", "Paint", 190, null },
                    { 20L, "", true, "Stock", "Washing thinner", "Paint", 200, null },
                    { 21L, "", true, "Stock", "Masking tape", "Paint", 210, null },
                    { 22L, "", true, "Stock", "Papers", "Paint", 220, null },
                    { 23L, "", true, "Stock", "Filter", "Paint", 230, null },
                    { 24L, "", true, "Stock", "Tack cloth", "Paint", 240, null },
                    { 25L, "", true, "Stock", "Plastic primer", "Paint", 250, null },
                    { 26L, "", true, "Paint", "Paint, under code (filler)", "Paint", 260, null },
                    { 27L, "", true, "Paint", "Paint, main", "Paint", 270, null },
                    { 28L, "", true, "Paint", "Paint, pearl", "Paint", 280, null },
                    { 29L, "", true, "Paint", "Paint, under body coating", "Paint", 290, null },
                    { 30L, "", true, "Stock", "Lacquer (Nippon)", "Paint", 300, null },
                    { 31L, "", true, "Stock", "Lacquer (Rapid)", "Paint", 310, null },
                    { 32L, "", true, "Stock", "Cotton waste", "Paint", 320, null },
                    { 33L, "", true, "Stock", "Cutting disc", "Denting", 10, null },
                    { 34L, "", true, "Stock", "Grinding disc", "Denting", 20, null },
                    { 35L, "", true, "Stock", "Flap disc", "Denting", 30, null },
                    { 36L, "", true, "Stock", "Grill bid", "Denting", 40, null },
                    { 37L, "", true, "Stock", "Plastic welding staples", "Denting", 50, null },
                    { 38L, "", true, "Stock", "Number plate holders", "Denting", 60, null },
                    { 39L, "", true, "Stock", "Cable tie", "Denting", 70, null },
                    { 40L, "", true, "Stock", "Nut and bolt", "InsuranceConsumables", 10, null },
                    { 41L, "", true, "Stock", "Clips", "InsuranceConsumables", 20, null },
                    { 42L, "", true, "Stock", "Double tape", "InsuranceConsumables", 30, null },
                    { 43L, "", true, "Stock", "Body sealant", "InsuranceConsumables", 40, null },
                    { 44L, "", true, "Stock", "Windscreen sealant", "InsuranceConsumables", 50, null },
                    { 45L, "", true, "Stock", "Bulbs", "InsuranceConsumables", 60, null },
                    { 46L, "", true, "Stock", "Brake oil", "InsuranceConsumables", 70, null },
                    { 47L, "", true, "Stock", "Coolant", "InsuranceConsumables", 80, null },
                    { 48L, "", true, "Stock", "Engine oil", "InsuranceConsumables", 90, null },
                    { 49L, "", true, "Stock", "Gear box oil", "InsuranceConsumables", 100, null },
                    { 50L, "", true, "Charge", "Wheel alignment", "InsuranceConsumables", 110, null },
                    { 51L, "", true, "Charge", "AC re-gas", "InsuranceConsumables", 120, null }
                });

            migrationBuilder.CreateIndex(
                name: "ix_jobs_repaint_of_job_id",
                table: "jobs",
                column: "repaint_of_job_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_job_repaint",
                table: "jobs",
                sql: "(job_type = 'Repaint') = (repaint_of_job_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_panel_type_rate",
                table: "panel_type_rates",
                sql: "paint_rate >= 0 AND touch_up_rate >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_cost_sheet_entries_job_id",
                table: "cost_sheet_entries",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_cost_sheet_entries_row_id",
                table: "cost_sheet_entries",
                column: "row_id");

            migrationBuilder.CreateIndex(
                name: "ix_cost_sheet_entries_stock_item_id",
                table: "cost_sheet_entries",
                column: "stock_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_cost_sheet_entries_supplier_id",
                table: "cost_sheet_entries",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_cost_sheet_rows_part_sort_order",
                table: "cost_sheet_rows",
                columns: new[] { "part", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_cost_sheet_rows_stock_item_id",
                table: "cost_sheet_rows",
                column: "stock_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_labour_lines_job_id",
                table: "labour_lines",
                column: "job_id");

            migrationBuilder.AddForeignKey(
                name: "fk_jobs_jobs_repaint_of_job_id",
                table: "jobs",
                column: "repaint_of_job_id",
                principalTable: "jobs",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
            // The printed rows were inserted with fixed ids; move the id sequence past them so new rows get fresh ids.
            migrationBuilder.Sql("SELECT setval(pg_get_serial_sequence('cost_sheet_rows', 'id'), (SELECT COALESCE(MAX(id), 1) FROM cost_sheet_rows));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_jobs_jobs_repaint_of_job_id",
                table: "jobs");

            migrationBuilder.DropTable(
                name: "cost_sheet_entries");

            migrationBuilder.DropTable(
                name: "labour_lines");

            migrationBuilder.DropTable(
                name: "cost_sheet_rows");

            migrationBuilder.DropIndex(
                name: "ix_jobs_repaint_of_job_id",
                table: "jobs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_job_repaint",
                table: "jobs");

            migrationBuilder.DropPrimaryKey(
                name: "pk_panel_type_rates",
                table: "panel_type_rates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_panel_type_rate",
                table: "panel_type_rates");

            migrationBuilder.DropColumn(
                name: "booth_line_up",
                table: "work_sections");

            migrationBuilder.DropColumn(
                name: "jig_mounting",
                table: "work_sections");

            migrationBuilder.DropColumn(
                name: "repaint_of_job_id",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "signed_by_store_keeper",
                table: "costing_sheets");

            migrationBuilder.DropColumn(
                name: "signed_by_workshop_manager",
                table: "costing_sheets");

            migrationBuilder.DropColumn(
                name: "paint_rate",
                table: "panel_type_rates");

            migrationBuilder.RenameTable(
                name: "panel_type_rates",
                newName: "panel_rates");

            migrationBuilder.RenameColumn(
                name: "note",
                table: "costing_sheets",
                newName: "handover_note");

            migrationBuilder.RenameColumn(
                name: "entered_by",
                table: "costing_sheets",
                newName: "handed_over_by");

            migrationBuilder.RenameColumn(
                name: "entered_at",
                table: "costing_sheets",
                newName: "handed_over_at");

            migrationBuilder.RenameColumn(
                name: "touch_up_rate",
                table: "panel_rates",
                newName: "rate_per_panel");

            migrationBuilder.RenameColumn(
                name: "panel_type",
                table: "panel_rates",
                newName: "body_type");

            migrationBuilder.AddPrimaryKey(
                name: "pk_panel_rates",
                table: "panel_rates",
                column: "body_type");

            migrationBuilder.AddCheckConstraint(
                name: "ck_panel_rate",
                table: "panel_rates",
                sql: "rate_per_panel >= 0");
        }
    }
}
