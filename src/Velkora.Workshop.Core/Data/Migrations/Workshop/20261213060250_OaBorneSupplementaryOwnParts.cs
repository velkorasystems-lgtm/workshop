using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class OaBorneSupplementaryOwnParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_invoices_claim_estimate_id",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ix_invoices_one_customer_bill",
                table: "invoices");

            migrationBuilder.AddColumn<bool>(
                name: "is_customer_parts",
                table: "suppliers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "garage_bears",
                table: "revision_decisions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_supplementary",
                table: "invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "revised_at",
                table: "invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_claim_estimate_id",
                table: "invoices",
                column: "claim_estimate_id",
                unique: true,
                filter: "kind = 'Insurer' AND NOT is_supplementary");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_one_customer_bill",
                table: "invoices",
                column: "job_id",
                unique: true,
                filter: "kind = 'Customer' AND NOT is_supplementary");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_invoices_claim_estimate_id",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ix_invoices_one_customer_bill",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "is_customer_parts",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "garage_bears",
                table: "revision_decisions");

            migrationBuilder.DropColumn(
                name: "is_supplementary",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "revised_at",
                table: "invoices");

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
        }
    }
}
