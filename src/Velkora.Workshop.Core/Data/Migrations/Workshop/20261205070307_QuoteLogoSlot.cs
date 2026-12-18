using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class QuoteLogoSlot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo");

            migrationBuilder.AddCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo",
                sql: "id IN (1, 2, 3, 4, 5)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo");

            migrationBuilder.AddCheckConstraint(
                name: "ck_logo_single_row",
                table: "garage_logo",
                sql: "id IN (1, 2, 3, 4)");
        }
    }
}
