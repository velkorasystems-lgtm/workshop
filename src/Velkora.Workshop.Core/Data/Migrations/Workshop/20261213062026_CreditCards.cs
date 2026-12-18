using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class CreditCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "bank_account_id",
                table: "payment_cards",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "payment_cards",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Debit");

            migrationBuilder.AddColumn<long>(
                name: "card_id",
                table: "journal_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.InsertData(
                table: "accounts",
                columns: new[] { "code", "is_system", "name", "type" },
                values: new object[] { 2160, true, "Credit cards owed", "Liability" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_card_debit_account",
                table: "payment_cards",
                sql: "kind <> 'Debit' OR bank_account_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_card_id",
                table: "journal_lines",
                column: "card_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journal_card",
                table: "journal_lines",
                sql: "account_code <> 2160 OR card_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_journal_lines_payment_cards_card_id",
                table: "journal_lines",
                column: "card_id",
                principalTable: "payment_cards",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_journal_lines_payment_cards_card_id",
                table: "journal_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_card_debit_account",
                table: "payment_cards");

            migrationBuilder.DropIndex(
                name: "ix_journal_lines_card_id",
                table: "journal_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journal_card",
                table: "journal_lines");

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 2160);

            migrationBuilder.DropColumn(
                name: "kind",
                table: "payment_cards");

            migrationBuilder.DropColumn(
                name: "card_id",
                table: "journal_lines");

            migrationBuilder.AlterColumn<long>(
                name: "bank_account_id",
                table: "payment_cards",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
