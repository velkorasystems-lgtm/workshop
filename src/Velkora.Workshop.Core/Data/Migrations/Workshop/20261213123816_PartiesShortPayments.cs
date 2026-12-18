using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class PartiesShortPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "agent_commission",
                table: "jobs",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "agent_name",
                table: "jobs",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "bill_to",
                table: "jobs",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "customer_invoice_id",
                table: "insurer_deductions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "customer_pays",
                table: "insurer_deductions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_job_agent_commission",
                table: "jobs",
                sql: "agent_commission IS NULL OR agent_commission >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_insurer_deductions_customer_invoice_id",
                table: "insurer_deductions",
                column: "customer_invoice_id");

            migrationBuilder.AddForeignKey(
                name: "fk_insurer_deductions_invoices_customer_invoice_id",
                table: "insurer_deductions",
                column: "customer_invoice_id",
                principalTable: "invoices",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_insurer_deductions_invoices_customer_invoice_id",
                table: "insurer_deductions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_job_agent_commission",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "ix_insurer_deductions_customer_invoice_id",
                table: "insurer_deductions");

            migrationBuilder.DropColumn(
                name: "agent_commission",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "agent_name",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "bill_to",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "customer_invoice_id",
                table: "insurer_deductions");

            migrationBuilder.DropColumn(
                name: "customer_pays",
                table: "insurer_deductions");
        }
    }
}
