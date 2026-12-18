using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class AuditHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_support",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "new_cost",
                table: "stock_item_changes",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "customers",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "backup_copies",
                columns: table => new
                {
                    device_id = table.Column<long>(type: "bigint", nullable: false),
                    document_id = table.Column<long>(type: "bigint", nullable: false),
                    copied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_backup_copies", x => new { x.device_id, x.document_id });
                    table.ForeignKey(
                        name: "fk_backup_copies_backup_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "backup_devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_backup_copies_job_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "job_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_backup_copies_document_id",
                table: "backup_copies",
                column: "document_id");

            // Files an office PC already confirmed go on that PC's own list.
            migrationBuilder.Sql("""
                INSERT INTO backup_copies (device_id, document_id, copied_at)
                SELECT pc_copied_by_device, id, pc_copied_at FROM job_documents
                WHERE pc_copied_by_device IS NOT NULL AND pc_copied_at IS NOT NULL
                ON CONFLICT DO NOTHING
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "backup_copies");

            migrationBuilder.DropColumn(
                name: "is_support",
                table: "users");

            migrationBuilder.DropColumn(
                name: "new_cost",
                table: "stock_item_changes");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "customers");
        }
    }
}
