using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class LettersAndCustomerWork : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "bank_account_name",
                table: "profile",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "bank_account_no",
                table: "profile",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "bank_branch",
                table: "profile",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "bank_name",
                table: "profile",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "letter_signatory",
                table: "profile",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "letter_signatory_title",
                table: "profile",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "address",
                table: "insurers",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "paid_by_customer",
                table: "estimates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Fill the address of insurers the garage already added, where the name is one we know.
            foreach (var (keys, address) in Velkora.Workshop.Core.Rules.KnownInsurers.List)
                foreach (var key in keys)
                    migrationBuilder.Sql($"UPDATE insurers SET address = '{address.Replace("'", "''")}' WHERE address = '' AND lower(name) LIKE '%{key}%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "bank_account_name",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "bank_account_no",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "bank_branch",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "bank_name",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "letter_signatory",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "letter_signatory_title",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "address",
                table: "insurers");

            migrationBuilder.DropColumn(
                name: "paid_by_customer",
                table: "estimates");
        }
    }
}
