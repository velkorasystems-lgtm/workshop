using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class Documents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "backup_devices",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    key_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_copy_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_backup_devices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "document_types",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    required_insurance = table.Column<bool>(type: "boolean", nullable: false),
                    required_personal = table.Column<bool>(type: "boolean", nullable: false),
                    required_mechanical = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "inventory_items",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_inventories",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    fuel_level = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    mileage = table.Column<int>(type: "integer", nullable: true),
                    remarks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    checked_by = table.Column<long>(type: "bigint", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_inventories", x => x.id);
                    table.ForeignKey(
                        name: "fk_vehicle_inventories_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "job_documents",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    document_type_id = table.Column<int>(type: "integer", nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    content_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    storage_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    uploaded_by = table.Column<long>(type: "bigint", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    pc_copied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    pc_copied_by_device = table.Column<long>(type: "bigint", nullable: true),
                    removed_from_server_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<long>(type: "bigint", nullable: true),
                    delete_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_documents", x => x.id);
                    table.ForeignKey(
                        name: "fk_job_documents_document_types_document_type_id",
                        column: x => x.document_type_id,
                        principalTable: "document_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_job_documents_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_inventory_lines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    inventory_id = table.Column<long>(type: "bigint", nullable: false),
                    item_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: true),
                    note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_inventory_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_vehicle_inventory_lines_vehicle_inventories_inventory_id",
                        column: x => x.inventory_id,
                        principalTable: "vehicle_inventories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "document_types",
                columns: new[] { "id", "is_active", "name", "required_insurance", "required_mechanical", "required_personal", "sort_order" },
                values: new object[,]
                {
                    { 1, true, "Claim form", true, false, false, 1 },
                    { 2, true, "Vehicle inventory sheet", true, true, true, 2 },
                    { 3, true, "Signed assessor sheet", true, false, false, 3 },
                    { 4, true, "Photos", false, false, false, 4 },
                    { 5, true, "Supplier bill", false, false, false, 5 },
                    { 6, true, "Other", false, false, false, 9 }
                });

            migrationBuilder.InsertData(
                table: "inventory_items",
                columns: new[] { "id", "is_active", "name", "sort_order" },
                values: new object[,]
                {
                    { 1, true, "Spare wheel", 1 },
                    { 2, true, "Jack and handle", 2 },
                    { 3, true, "Wheel spanner", 3 },
                    { 4, true, "Tool kit", 4 },
                    { 5, true, "Radio or head unit", 5 },
                    { 6, true, "Floor mats", 6 },
                    { 7, true, "Wheel caps", 7 },
                    { 8, true, "Mud flaps", 8 },
                    { 9, true, "Owner's manual", 9 },
                    { 10, true, "Service book", 10 },
                    { 11, true, "Keys and remote", 11 },
                    { 12, true, "Cigarette lighter", 12 },
                    { 13, true, "Antenna", 13 },
                    { 14, true, "First aid kit", 14 },
                    { 15, true, "Personal items", 15 }
                });

            migrationBuilder.CreateIndex(
                name: "ix_backup_devices_key_hash",
                table: "backup_devices",
                column: "key_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_types_name",
                table: "document_types",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inventory_items_name",
                table: "inventory_items",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_job_documents_document_type_id",
                table: "job_documents",
                column: "document_type_id");

            migrationBuilder.CreateIndex(
                name: "ix_job_documents_job_id",
                table: "job_documents",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_job_documents_pc_copied_at",
                table: "job_documents",
                column: "pc_copied_at");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_inventories_job_id",
                table: "vehicle_inventories",
                column: "job_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_inventory_lines_inventory_id",
                table: "vehicle_inventory_lines",
                column: "inventory_id");

            // The starting rows above use fixed ids; move the id counters past them.
            migrationBuilder.Sql("ALTER TABLE document_types ALTER COLUMN id RESTART WITH 100; ALTER TABLE inventory_items ALTER COLUMN id RESTART WITH 100;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "backup_devices");

            migrationBuilder.DropTable(
                name: "inventory_items");

            migrationBuilder.DropTable(
                name: "job_documents");

            migrationBuilder.DropTable(
                name: "vehicle_inventory_lines");

            migrationBuilder.DropTable(
                name: "document_types");

            migrationBuilder.DropTable(
                name: "vehicle_inventories");
        }
    }
}
