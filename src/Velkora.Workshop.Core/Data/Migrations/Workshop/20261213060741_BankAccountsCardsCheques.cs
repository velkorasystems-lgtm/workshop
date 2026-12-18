using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class BankAccountsCardsCheques : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "bank_account_id",
                table: "supplier_payments",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "card_id",
                table: "supplier_payments",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "cheque_date",
                table: "supplier_payments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cheque_no",
                table: "supplier_payments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "cheque_state",
                table: "supplier_payments",
                type: "character varying(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cheque_state_at",
                table: "supplier_payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "bank_account_id",
                table: "receipts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "card_id",
                table: "receipts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "bank_account_id",
                table: "journal_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "bank_account_id",
                table: "expenses",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "card_id",
                table: "expenses",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bank_accounts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    bank = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    branch = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    account_no = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_accounts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "petty_cash_counts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    expected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    counted = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    note = table.Column<string>(type: "text", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    by = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_petty_cash_counts", x => x.id);
                    table.CheckConstraint("ck_petty_count", "counted >= 0 AND difference = counted - expected");
                });

            migrationBuilder.CreateTable(
                name: "payment_cards",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    last4 = table.Column<string>(type: "character(4)", fixedLength: true, maxLength: 4, nullable: false),
                    bank = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    bank_account_id = table.Column<long>(type: "bigint", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_cards", x => x.id);
                    table.CheckConstraint("ck_card_last4", "last4 ~ '^[0-9]{4}$'");
                    table.ForeignKey(
                        name: "fk_payment_cards_bank_accounts_bank_account_id",
                        column: x => x.bank_account_id,
                        principalTable: "bank_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "accounts",
                columns: new[] { "code", "is_system", "name", "type" },
                values: new object[,]
                {
                    { 2150, true, "Cheques written, not yet cleared", "Liability" },
                    { 5750, true, "Petty cash short or over", "Expense" }
                });

            migrationBuilder.InsertData(
                table: "bank_accounts",
                columns: new[] { "id", "account_no", "bank", "branch", "created_at", "is_active", "name" },
                values: new object[] { 1L, "", "", "", new DateTimeOffset(new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "MAIN ACCOUNT" });

            // The first account takes the garage's bank details from its profile, and every bank amount from before 1.7.0.
            migrationBuilder.Sql("SELECT setval(pg_get_serial_sequence('bank_accounts', 'id'), GREATEST((SELECT max(id) FROM bank_accounts), 1));");
            migrationBuilder.Sql("UPDATE bank_accounts b SET bank = upper(coalesce(p.bank_name, '')), branch = upper(coalesce(p.bank_branch, '')), account_no = coalesce(p.bank_account_no, '') FROM profile p WHERE b.id = 1 AND p.bank_name <> '';");
            // Journal lines are read only; the guard is lifted only to name the account on old bank lines.
            migrationBuilder.Sql("ALTER TABLE journal_lines DISABLE TRIGGER trg_journal_lines_read_only;");
            migrationBuilder.Sql("UPDATE journal_lines SET bank_account_id = 1 WHERE account_code = 1010 AND bank_account_id IS NULL;");
            migrationBuilder.Sql("ALTER TABLE journal_lines ENABLE TRIGGER trg_journal_lines_read_only;");
            migrationBuilder.Sql("UPDATE receipts SET bank_account_id = 1 WHERE (method IN ('Bank', 'Card') OR cheque_state = 'Deposited') AND bank_account_id IS NULL;");
            migrationBuilder.Sql("UPDATE expenses SET bank_account_id = 1 WHERE paid_from = 1010 AND bank_account_id IS NULL;");
            migrationBuilder.Sql("UPDATE supplier_payments SET bank_account_id = 1 WHERE method IN ('Bank', 'Cheque') AND bank_account_id IS NULL;");
            // Cheques paid to shops before 1.7.0 went straight out of the bank, so they count as cleared.
            migrationBuilder.Sql("UPDATE supplier_payments SET cheque_no = CASE WHEN reference <> '' THEN left(reference, 20) ELSE 'BEFORE 1.7' END, cheque_date = paid_on, cheque_state = 'Cleared', cheque_state_at = created_at WHERE method = 'Cheque' AND cheque_state IS NULL;");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_payments_bank_account_id",
                table: "supplier_payments",
                column: "bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_payments_card_id",
                table: "supplier_payments",
                column: "card_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_payments_cheque_state",
                table: "supplier_payments",
                column: "cheque_state");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payment_cheque",
                table: "supplier_payments",
                sql: "method <> 'Cheque' OR (cheque_no <> '' AND cheque_date IS NOT NULL AND cheque_state IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_receipts_bank_account_id",
                table: "receipts",
                column: "bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_receipts_card_id",
                table: "receipts",
                column: "card_id");

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_bank_account_id",
                table: "journal_lines",
                column: "bank_account_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journal_bank_account",
                table: "journal_lines",
                sql: "account_code <> 1010 OR bank_account_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_expenses_bank_account_id",
                table: "expenses",
                column: "bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_expenses_card_id",
                table: "expenses",
                column: "card_id");

            migrationBuilder.CreateIndex(
                name: "ix_bank_accounts_name",
                table: "bank_accounts",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_cards_bank_account_id",
                table: "payment_cards",
                column: "bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_petty_cash_counts_date",
                table: "petty_cash_counts",
                column: "date",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_expenses_bank_accounts_bank_account_id",
                table: "expenses",
                column: "bank_account_id",
                principalTable: "bank_accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_expenses_payment_cards_card_id",
                table: "expenses",
                column: "card_id",
                principalTable: "payment_cards",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_journal_lines_bank_accounts_bank_account_id",
                table: "journal_lines",
                column: "bank_account_id",
                principalTable: "bank_accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_receipts_bank_accounts_bank_account_id",
                table: "receipts",
                column: "bank_account_id",
                principalTable: "bank_accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_receipts_payment_cards_card_id",
                table: "receipts",
                column: "card_id",
                principalTable: "payment_cards",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_supplier_payments_bank_accounts_bank_account_id",
                table: "supplier_payments",
                column: "bank_account_id",
                principalTable: "bank_accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_supplier_payments_payment_cards_card_id",
                table: "supplier_payments",
                column: "card_id",
                principalTable: "payment_cards",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_expenses_bank_accounts_bank_account_id",
                table: "expenses");

            migrationBuilder.DropForeignKey(
                name: "fk_expenses_payment_cards_card_id",
                table: "expenses");

            migrationBuilder.DropForeignKey(
                name: "fk_journal_lines_bank_accounts_bank_account_id",
                table: "journal_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_receipts_bank_accounts_bank_account_id",
                table: "receipts");

            migrationBuilder.DropForeignKey(
                name: "fk_receipts_payment_cards_card_id",
                table: "receipts");

            migrationBuilder.DropForeignKey(
                name: "fk_supplier_payments_bank_accounts_bank_account_id",
                table: "supplier_payments");

            migrationBuilder.DropForeignKey(
                name: "fk_supplier_payments_payment_cards_card_id",
                table: "supplier_payments");

            migrationBuilder.DropTable(
                name: "payment_cards");

            migrationBuilder.DropTable(
                name: "petty_cash_counts");

            migrationBuilder.DropTable(
                name: "bank_accounts");

            migrationBuilder.DropIndex(
                name: "ix_supplier_payments_bank_account_id",
                table: "supplier_payments");

            migrationBuilder.DropIndex(
                name: "ix_supplier_payments_card_id",
                table: "supplier_payments");

            migrationBuilder.DropIndex(
                name: "ix_supplier_payments_cheque_state",
                table: "supplier_payments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payment_cheque",
                table: "supplier_payments");

            migrationBuilder.DropIndex(
                name: "ix_receipts_bank_account_id",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "ix_receipts_card_id",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "ix_journal_lines_bank_account_id",
                table: "journal_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journal_bank_account",
                table: "journal_lines");

            migrationBuilder.DropIndex(
                name: "ix_expenses_bank_account_id",
                table: "expenses");

            migrationBuilder.DropIndex(
                name: "ix_expenses_card_id",
                table: "expenses");

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 2150);

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 5750);

            migrationBuilder.DropColumn(
                name: "bank_account_id",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "card_id",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "cheque_date",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "cheque_no",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "cheque_state",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "cheque_state_at",
                table: "supplier_payments");

            migrationBuilder.DropColumn(
                name: "bank_account_id",
                table: "receipts");

            migrationBuilder.DropColumn(
                name: "card_id",
                table: "receipts");

            migrationBuilder.DropColumn(
                name: "bank_account_id",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "bank_account_id",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "card_id",
                table: "expenses");
        }
    }
}
