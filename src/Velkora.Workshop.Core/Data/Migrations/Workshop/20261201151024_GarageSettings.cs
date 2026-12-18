using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class GarageSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "finish_photos_before_invoice",
                table: "profile",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "technician_logins",
                table: "profile",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.InsertData(
                table: "document_types",
                columns: new[] { "id", "is_active", "name", "required_insurance", "required_mechanical", "required_personal", "sort_order" },
                values: new object[] { 7, true, "Finish photos", false, false, false, 6 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "document_types",
                keyColumn: "id",
                keyValue: 7);

            migrationBuilder.DropColumn(
                name: "finish_photos_before_invoice",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "technician_logins",
                table: "profile");
        }
    }
}
