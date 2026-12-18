using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class ClaimsAndJobCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_movement_qty",
                table: "stock_movements");

            migrationBuilder.DropIndex(
                name: "ix_invoices_job_id_kind",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoice_amounts",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo");

            migrationBuilder.AddColumn<long>(
                name: "claim_estimate_id",
                table: "invoices",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "discount",
                table: "invoices",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "bill_price",
                table: "expenses",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "charge",
                table: "expenses",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "invoice_id",
                table: "expenses",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "job_id",
                table: "expenses",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "accident_date",
                table: "estimates",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "claim_estimate_id",
                table: "estimates",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "claim_no",
                table: "estimates",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "insurer_id",
                table: "estimates",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_claim",
                table: "estimates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "policy_no",
                table: "estimates",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.InsertData(
                table: "accounts",
                columns: new[] { "code", "is_system", "name", "type" },
                values: new object[,]
                {
                    { 4200, true, "Job charges to customers", "Income" },
                    { 5600, true, "Job expenses and free services", "Expense" },
                    { 5700, true, "Stock count and rate changes", "Expense" }
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_movement_qty",
                table: "stock_movements",
                sql: "quantity <> 0 OR type = 'RateChange'");

            // Existing insurer invoices belong to the main estimate's claim.
            migrationBuilder.Sql("UPDATE invoices i SET claim_estimate_id = e.id FROM estimates e WHERE e.job_id = i.job_id AND e.number = 0 AND i.kind = 'Insurer';");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_claim_estimate_id",
                table: "invoices",
                column: "claim_estimate_id",
                unique: true,
                filter: "kind = 'Insurer'");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_one_customer_bill",
                table: "invoices",
                column: "job_id",
                unique: true,
                filter: "kind = 'Customer'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoice_amounts",
                table: "invoices",
                sql: "total >= 0 AND discount >= 0 AND received >= 0 AND deducted >= 0 AND credited >= 0 AND received + deducted + credited <= total");

            migrationBuilder.AddCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo",
                sql: "id IN (1, 2, 3)");

            migrationBuilder.CreateIndex(
                name: "ix_expenses_invoice_id",
                table: "expenses",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_expenses_job_id",
                table: "expenses",
                column: "job_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_expense_job_charge",
                table: "expenses",
                sql: "(job_id IS NULL AND charge IS NULL AND bill_price IS NULL) OR (job_id IS NOT NULL AND charge IS NOT NULL AND (charge = 'CostOnly' OR bill_price >= 0))");

            migrationBuilder.CreateIndex(
                name: "ix_estimates_claim_estimate_id",
                table: "estimates",
                column: "claim_estimate_id");

            migrationBuilder.CreateIndex(
                name: "ix_estimates_insurer_id",
                table: "estimates",
                column: "insurer_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_estimate_claim",
                table: "estimates",
                sql: "NOT is_claim OR (number > 0 AND insurer_id IS NOT NULL AND NOT paid_by_customer AND claim_estimate_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_estimates_estimates_claim_estimate_id",
                table: "estimates",
                column: "claim_estimate_id",
                principalTable: "estimates",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_estimates_insurers_insurer_id",
                table: "estimates",
                column: "insurer_id",
                principalTable: "insurers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_expenses_invoices_invoice_id",
                table: "expenses",
                column: "invoice_id",
                principalTable: "invoices",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_expenses_jobs_job_id",
                table: "expenses",
                column: "job_id",
                principalTable: "jobs",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_estimates_claim_estimate_id",
                table: "invoices",
                column: "claim_estimate_id",
                principalTable: "estimates",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_estimates_estimates_claim_estimate_id",
                table: "estimates");

            migrationBuilder.DropForeignKey(
                name: "fk_estimates_insurers_insurer_id",
                table: "estimates");

            migrationBuilder.DropForeignKey(
                name: "fk_expenses_invoices_invoice_id",
                table: "expenses");

            migrationBuilder.DropForeignKey(
                name: "fk_expenses_jobs_job_id",
                table: "expenses");

            migrationBuilder.DropForeignKey(
                name: "fk_invoices_estimates_claim_estimate_id",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_movement_qty",
                table: "stock_movements");

            migrationBuilder.DropIndex(
                name: "ix_invoices_claim_estimate_id",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ix_invoices_one_customer_bill",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoice_amounts",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo");

            migrationBuilder.DropIndex(
                name: "ix_expenses_invoice_id",
                table: "expenses");

            migrationBuilder.DropIndex(
                name: "ix_expenses_job_id",
                table: "expenses");

            migrationBuilder.DropCheckConstraint(
                name: "ck_expense_job_charge",
                table: "expenses");

            migrationBuilder.DropIndex(
                name: "ix_estimates_claim_estimate_id",
                table: "estimates");

            migrationBuilder.DropIndex(
                name: "ix_estimates_insurer_id",
                table: "estimates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_estimate_claim",
                table: "estimates");

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 4200);

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 5600);

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 5700);

            migrationBuilder.DropColumn(
                name: "claim_estimate_id",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "discount",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "bill_price",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "charge",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "invoice_id",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "job_id",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "accident_date",
                table: "estimates");

            migrationBuilder.DropColumn(
                name: "claim_estimate_id",
                table: "estimates");

            migrationBuilder.DropColumn(
                name: "claim_no",
                table: "estimates");

            migrationBuilder.DropColumn(
                name: "insurer_id",
                table: "estimates");

            migrationBuilder.DropColumn(
                name: "is_claim",
                table: "estimates");

            migrationBuilder.DropColumn(
                name: "policy_no",
                table: "estimates");

            migrationBuilder.AddCheckConstraint(
                name: "ck_movement_qty",
                table: "stock_movements",
                sql: "quantity <> 0");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_job_id_kind",
                table: "invoices",
                columns: new[] { "job_id", "kind" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoice_amounts",
                table: "invoices",
                sql: "total >= 0 AND received >= 0 AND deducted >= 0 AND credited >= 0 AND received + deducted + credited <= total");

            migrationBuilder.AddCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo",
                sql: "id = 1");
        }
    }
}
