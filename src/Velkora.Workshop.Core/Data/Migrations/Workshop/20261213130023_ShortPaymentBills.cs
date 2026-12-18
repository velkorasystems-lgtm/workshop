using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class ShortPaymentBills : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_short_payment",
                table: "invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Bills made earlier for an insurer short payment are marked as such.
            migrationBuilder.Sql("UPDATE invoices SET is_short_payment = true WHERE id IN (SELECT customer_invoice_id FROM insurer_deductions WHERE customer_invoice_id IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_short_payment",
                table: "invoices");
        }
    }
}
