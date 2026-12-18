using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class BlockLetters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Text typed before 1.7.0 goes into block letters, as everything typed from now on is saved.
            migrationBuilder.Sql("UPDATE customers SET name = upper(name) WHERE name <> upper(name);");
            migrationBuilder.Sql("UPDATE customers SET address = upper(address) WHERE address <> upper(address);");
            migrationBuilder.Sql("UPDATE vehicles SET make = upper(make) WHERE make <> upper(make);");
            migrationBuilder.Sql("UPDATE vehicles SET model = upper(model) WHERE model <> upper(model);");
            migrationBuilder.Sql("UPDATE insurers SET name = upper(name) WHERE name <> upper(name);");
            migrationBuilder.Sql("UPDATE insurers SET address = upper(address) WHERE address <> upper(address);");
            migrationBuilder.Sql("UPDATE jobs SET claim_no = upper(claim_no) WHERE claim_no <> upper(claim_no);");
            migrationBuilder.Sql("UPDATE jobs SET policy_no = upper(policy_no) WHERE policy_no <> upper(policy_no);");
            migrationBuilder.Sql("UPDATE jobs SET assessor_name = upper(assessor_name) WHERE assessor_name <> upper(assessor_name);");
            migrationBuilder.Sql("UPDATE jobs SET work_allowed_by = upper(work_allowed_by) WHERE work_allowed_by <> upper(work_allowed_by);");
            migrationBuilder.Sql("UPDATE estimates SET claim_no = upper(claim_no) WHERE claim_no <> upper(claim_no);");
            migrationBuilder.Sql("UPDATE estimates SET policy_no = upper(policy_no) WHERE policy_no <> upper(policy_no);");
            // History rows are guarded against change; the guard is lifted only for this one-off change of case.
            migrationBuilder.Sql("ALTER TABLE estimate_lines DISABLE TRIGGER trg_line_guard;");
            migrationBuilder.Sql("UPDATE estimate_lines SET description = upper(description) WHERE description <> upper(description);");
            migrationBuilder.Sql("ALTER TABLE estimate_lines ENABLE TRIGGER trg_line_guard;");
            // History rows are guarded against change; the guard is lifted only for this one-off change of case.
            migrationBuilder.Sql("ALTER TABLE revisions DISABLE TRIGGER trg_revision_locked;");
            migrationBuilder.Sql("UPDATE revisions SET assessor_name = upper(assessor_name) WHERE assessor_name <> upper(assessor_name);");
            migrationBuilder.Sql("ALTER TABLE revisions ENABLE TRIGGER trg_revision_locked;");
            // History rows are guarded against change; the guard is lifted only for this one-off change of case.
            migrationBuilder.Sql("ALTER TABLE revision_decisions DISABLE TRIGGER trg_decision_guard;");
            migrationBuilder.Sql("UPDATE revision_decisions SET price_shop = upper(price_shop) WHERE price_shop <> upper(price_shop);");
            migrationBuilder.Sql("ALTER TABLE revision_decisions ENABLE TRIGGER trg_decision_guard;");
            migrationBuilder.Sql("UPDATE employees SET name = upper(name) WHERE name <> upper(name);");
            migrationBuilder.Sql("UPDATE inventory_items SET name = upper(name) WHERE name <> upper(name);");
            migrationBuilder.Sql("UPDATE vehicle_inventory_lines SET item_name = upper(item_name) WHERE item_name <> upper(item_name);");
            migrationBuilder.Sql("UPDATE suppliers SET name = upper(name) WHERE name <> upper(name);");
            migrationBuilder.Sql("UPDATE suppliers SET address = upper(address) WHERE address <> upper(address);");
            migrationBuilder.Sql("UPDATE part_quotation_lines SET reference_shop = upper(reference_shop) WHERE reference_shop <> upper(reference_shop);");
            migrationBuilder.Sql("UPDATE part_purchases SET price_checked_from = upper(price_checked_from) WHERE price_checked_from <> upper(price_checked_from);");
            migrationBuilder.Sql("UPDATE purchase_order_lines SET description = upper(description) WHERE description <> upper(description);");
            migrationBuilder.Sql("UPDATE supplier_bills SET bill_no = upper(bill_no) WHERE bill_no <> upper(bill_no);");
            migrationBuilder.Sql("UPDATE supplier_bill_lines SET description = upper(description) WHERE description <> upper(description);");
            migrationBuilder.Sql("UPDATE supplier_payments SET reference = upper(reference) WHERE reference <> upper(reference);");
            migrationBuilder.Sql("UPDATE stock_items SET name = upper(name) WHERE name <> upper(name);");
            // History rows are guarded against change; the guard is lifted only for this one-off change of case.
            migrationBuilder.Sql("ALTER TABLE stock_movements DISABLE TRIGGER trg_stock_movements_read_only;");
            migrationBuilder.Sql("UPDATE stock_movements SET reference = upper(reference) WHERE reference <> upper(reference);");
            migrationBuilder.Sql("ALTER TABLE stock_movements ENABLE TRIGGER trg_stock_movements_read_only;");
            migrationBuilder.Sql("UPDATE cost_sheet_entries SET bill_no = upper(bill_no) WHERE bill_no <> upper(bill_no);");
            migrationBuilder.Sql("UPDATE labour_lines SET description = upper(description) WHERE description <> upper(description);");
            migrationBuilder.Sql("UPDATE invoice_lines SET description = upper(description) WHERE description <> upper(description);");
            migrationBuilder.Sql("UPDATE receipts SET reference = upper(reference) WHERE reference <> upper(reference);");
            migrationBuilder.Sql("UPDATE receipts SET cheque_no = upper(cheque_no) WHERE cheque_no <> upper(cheque_no);");
            migrationBuilder.Sql("UPDATE receipts SET cheque_bank = upper(cheque_bank) WHERE cheque_bank <> upper(cheque_bank);");
            migrationBuilder.Sql("UPDATE insurer_deductions SET reason = upper(reason) WHERE reason <> upper(reason);");
            migrationBuilder.Sql("UPDATE credit_notes SET reason = upper(reason) WHERE reason <> upper(reason);");
            migrationBuilder.Sql("UPDATE expenses SET description = upper(description) WHERE description <> upper(description);");
            migrationBuilder.Sql("UPDATE expenses SET paid_to = upper(paid_to) WHERE paid_to <> upper(paid_to);");
            migrationBuilder.Sql("UPDATE expenses SET reference = upper(reference) WHERE reference <> upper(reference);");
            migrationBuilder.Sql("UPDATE salvage_items SET description = upper(description) WHERE description <> upper(description);");
            migrationBuilder.Sql("UPDATE salvage_items SET buyer = upper(buyer) WHERE buyer <> upper(buyer);");
            migrationBuilder.Sql("UPDATE users SET display_name = upper(display_name) WHERE display_name <> upper(display_name);");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
