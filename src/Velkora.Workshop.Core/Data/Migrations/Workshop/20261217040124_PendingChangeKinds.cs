using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class PendingChangeKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_item_changes_item_id",
                table: "stock_item_changes");

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "stock_item_changes",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateIndex(
                name: "ix_stock_item_changes_pending_details",
                table: "stock_item_changes",
                column: "item_id",
                unique: true,
                filter: "state = 'Pending' AND new_cost IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_stock_item_changes_pending_rate",
                table: "stock_item_changes",
                column: "item_id",
                unique: true,
                filter: "state = 'Pending' AND new_cost IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_item_changes_pending_details",
                table: "stock_item_changes");

            migrationBuilder.DropIndex(
                name: "ix_stock_item_changes_pending_rate",
                table: "stock_item_changes");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "stock_item_changes");

            migrationBuilder.CreateIndex(
                name: "ix_stock_item_changes_item_id",
                table: "stock_item_changes",
                column: "item_id",
                unique: true,
                filter: "state = 'Pending'");
        }
    }
}
