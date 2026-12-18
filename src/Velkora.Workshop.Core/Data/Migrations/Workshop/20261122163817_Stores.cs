using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class Stores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "job_id",
                table: "supplier_bills",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "allocated_at",
                table: "supplier_bill_lines",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "allocated_by",
                table: "supplier_bill_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "quantity",
                table: "supplier_bill_lines",
                type: "numeric(14,4)",
                precision: 14,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "received_at",
                table: "supplier_bill_lines",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "received_by",
                table: "supplier_bill_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "stock_item_id",
                table: "supplier_bill_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "costing_sheets",
                columns: table => new
                {
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    handed_over_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    handed_over_by = table.Column<long>(type: "bigint", nullable: true),
                    handover_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    allocated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    allocated_by = table.Column<long>(type: "bigint", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_costing_sheets", x => x.job_id);
                    table.ForeignKey(
                        name: "fk_costing_sheets_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "paint_machines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    charge_per_gram = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paint_machines", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "stock_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    category = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    unit = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    reorder_level = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    qty_on_hand = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    avg_cost = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_items", x => x.id);
                    table.CheckConstraint("ck_stock_reorder", "reorder_level >= 0");
                });

            migrationBuilder.CreateTable(
                name: "worker_earnings",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    section = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    paid = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_worker_earnings", x => x.id);
                    table.CheckConstraint("ck_earning", "amount >= 0 AND paid >= 0 AND paid <= amount");
                    table.ForeignKey(
                        name: "fk_worker_earnings_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_worker_earnings_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "paint_formulas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    machine_id = table.Column<long>(type: "bigint", nullable: false),
                    colour_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    colour_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    variant = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paint_formulas", x => x.id);
                    table.ForeignKey(
                        name: "fk_paint_formulas_paint_machines_machine_id",
                        column: x => x.machine_id,
                        principalTable: "paint_machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "material_requests",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    section = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    item_id = table.Column<long>(type: "bigint", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    extra = table.Column<bool>(type: "boolean", nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: true),
                    state = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    approved_by = table.Column<long>(type: "bigint", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    movement_id = table.Column<long>(type: "bigint", nullable: true),
                    store_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_material_requests", x => x.id);
                    table.CheckConstraint("ck_request_qty", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_material_requests_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_material_requests_stock_items_item_id",
                        column: x => x.item_id,
                        principalTable: "stock_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "paint_bases",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    machine_id = table.Column<long>(type: "bigint", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    price_per_kg = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    price_from = table.Column<DateOnly>(type: "date", nullable: false),
                    swatch = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    stock_item_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paint_bases", x => x.id);
                    table.CheckConstraint("ck_base_price", "price_per_kg >= 0");
                    table.ForeignKey(
                        name: "fk_paint_bases_paint_machines_machine_id",
                        column: x => x.machine_id,
                        principalTable: "paint_machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paint_bases_stock_items_stock_item_id",
                        column: x => x.stock_item_id,
                        principalTable: "stock_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    item_id = table.Column<long>(type: "bigint", nullable: false),
                    type = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    value = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    job_id = table.Column<long>(type: "bigint", nullable: true),
                    section = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    at_handover = table.Column<bool>(type: "boolean", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    by = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movements", x => x.id);
                    table.CheckConstraint("ck_movement_qty", "quantity <> 0");
                    table.ForeignKey(
                        name: "fk_stock_movements_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_stock_items_item_id",
                        column: x => x.item_id,
                        principalTable: "stock_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "paint_mixes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    machine_id = table.Column<long>(type: "bigint", nullable: false),
                    formula_id = table.Column<long>(type: "bigint", nullable: false),
                    colour_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    colour_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    grams = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    base_cost = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    charge_per_gram = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    machine_charge = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    at_handover = table.Column<bool>(type: "boolean", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    by = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paint_mixes", x => x.id);
                    table.CheckConstraint("ck_mix_grams", "grams > 0");
                    table.ForeignKey(
                        name: "fk_paint_mixes_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paint_mixes_paint_formulas_formula_id",
                        column: x => x.formula_id,
                        principalTable: "paint_formulas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "paint_formula_lines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    formula_id = table.Column<long>(type: "bigint", nullable: false),
                    base_id = table.Column<long>(type: "bigint", nullable: false),
                    grams_per1000 = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paint_formula_lines", x => x.id);
                    table.CheckConstraint("ck_formula_grams", "grams_per1000 > 0");
                    table.ForeignKey(
                        name: "fk_paint_formula_lines_paint_bases_base_id",
                        column: x => x.base_id,
                        principalTable: "paint_bases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paint_formula_lines_paint_formulas_formula_id",
                        column: x => x.formula_id,
                        principalTable: "paint_formulas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "paint_mix_lines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    mix_id = table.Column<long>(type: "bigint", nullable: false),
                    base_id = table.Column<long>(type: "bigint", nullable: false),
                    grams = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    price_per_kg = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    cost = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paint_mix_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_paint_mix_lines_paint_bases_base_id",
                        column: x => x.base_id,
                        principalTable: "paint_bases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paint_mix_lines_paint_mixes_mix_id",
                        column: x => x.mix_id,
                        principalTable: "paint_mixes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_bill_lines_stock_item_id",
                table: "supplier_bill_lines",
                column: "stock_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_material_requests_item_id",
                table: "material_requests",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_material_requests_job_id",
                table: "material_requests",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_material_requests_state",
                table: "material_requests",
                column: "state");

            migrationBuilder.CreateIndex(
                name: "ix_paint_bases_machine_id_code",
                table: "paint_bases",
                columns: new[] { "machine_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_paint_bases_stock_item_id",
                table: "paint_bases",
                column: "stock_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_paint_formula_lines_base_id",
                table: "paint_formula_lines",
                column: "base_id");

            migrationBuilder.CreateIndex(
                name: "ix_paint_formula_lines_formula_id",
                table: "paint_formula_lines",
                column: "formula_id");

            migrationBuilder.CreateIndex(
                name: "ix_paint_formulas_machine_id_colour_key_variant",
                table: "paint_formulas",
                columns: new[] { "machine_id", "colour_key", "variant" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_paint_machines_name",
                table: "paint_machines",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_paint_mix_lines_base_id",
                table: "paint_mix_lines",
                column: "base_id");

            migrationBuilder.CreateIndex(
                name: "ix_paint_mix_lines_mix_id",
                table: "paint_mix_lines",
                column: "mix_id");

            migrationBuilder.CreateIndex(
                name: "ix_paint_mixes_formula_id",
                table: "paint_mixes",
                column: "formula_id");

            migrationBuilder.CreateIndex(
                name: "ix_paint_mixes_job_id",
                table: "paint_mixes",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_items_name",
                table: "stock_items",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_at",
                table: "stock_movements",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_item_id",
                table: "stock_movements",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_job_id",
                table: "stock_movements",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_worker_earnings_employee_id",
                table: "worker_earnings",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_worker_earnings_job_id_section_employee_id",
                table: "worker_earnings",
                columns: new[] { "job_id", "section", "employee_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_supplier_bill_lines_stock_items_stock_item_id",
                table: "supplier_bill_lines",
                column: "stock_item_id",
                principalTable: "stock_items",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Stock movements are a ledger too: they are never changed or removed. Mistakes are put right with a new movement.
            migrationBuilder.Sql(@"
CREATE FUNCTION stock_movements_read_only() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN RAISE EXCEPTION 'Stock movements can not be changed. Record a new movement instead.'; END $$;
CREATE TRIGGER trg_stock_movements_read_only BEFORE UPDATE OR DELETE ON stock_movements FOR EACH ROW EXECUTE FUNCTION stock_movements_read_only();
ALTER TABLE stock_items ADD CONSTRAINT ck_stock_not_negative CHECK (qty_on_hand >= 0);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_supplier_bill_lines_stock_items_stock_item_id",
                table: "supplier_bill_lines");

            migrationBuilder.DropTable(
                name: "costing_sheets");

            migrationBuilder.DropTable(
                name: "material_requests");

            migrationBuilder.DropTable(
                name: "paint_formula_lines");

            migrationBuilder.DropTable(
                name: "paint_mix_lines");

            migrationBuilder.DropTable(
                name: "stock_movements");

            migrationBuilder.DropTable(
                name: "worker_earnings");

            migrationBuilder.DropTable(
                name: "paint_bases");

            migrationBuilder.DropTable(
                name: "paint_mixes");

            migrationBuilder.DropTable(
                name: "stock_items");

            migrationBuilder.DropTable(
                name: "paint_formulas");

            migrationBuilder.DropTable(
                name: "paint_machines");

            migrationBuilder.DropIndex(
                name: "ix_supplier_bill_lines_stock_item_id",
                table: "supplier_bill_lines");

            migrationBuilder.DropColumn(
                name: "allocated_at",
                table: "supplier_bill_lines");

            migrationBuilder.DropColumn(
                name: "allocated_by",
                table: "supplier_bill_lines");

            migrationBuilder.DropColumn(
                name: "quantity",
                table: "supplier_bill_lines");

            migrationBuilder.DropColumn(
                name: "received_at",
                table: "supplier_bill_lines");

            migrationBuilder.DropColumn(
                name: "received_by",
                table: "supplier_bill_lines");

            migrationBuilder.DropColumn(
                name: "stock_item_id",
                table: "supplier_bill_lines");

            migrationBuilder.AlterColumn<long>(
                name: "job_id",
                table: "supplier_bills",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
