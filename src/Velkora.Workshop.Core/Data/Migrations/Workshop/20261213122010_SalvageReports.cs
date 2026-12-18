using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class SalvageReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "salvage_reports",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    claim_estimate_id = table.Column<long>(type: "bigint", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    signed_document_id = table.Column<long>(type: "bigint", nullable: true),
                    signed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    signed_by = table.Column<long>(type: "bigint", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salvage_reports", x => x.id);
                    table.CheckConstraint("ck_salvage_report_signed", "signed_document_id IS NULL OR signed_at IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_salvage_reports_estimates_claim_estimate_id",
                        column: x => x.claim_estimate_id,
                        principalTable: "estimates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_salvage_reports_job_documents_signed_document_id",
                        column: x => x.signed_document_id,
                        principalTable: "job_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_salvage_reports_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "salvage_report_lines",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    report_id = table.Column<long>(type: "bigint", nullable: false),
                    line_id = table.Column<long>(type: "bigint", nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salvage_report_lines", x => x.id);
                    table.CheckConstraint("ck_salvage_line_qty", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_salvage_report_lines_estimate_lines_line_id",
                        column: x => x.line_id,
                        principalTable: "estimate_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_salvage_report_lines_salvage_reports_report_id",
                        column: x => x.report_id,
                        principalTable: "salvage_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "document_types",
                columns: new[] { "id", "is_active", "name", "required_insurance", "required_mechanical", "required_personal", "sort_order" },
                values: new object[] { 8, true, "Signed salvage report", false, false, false, 7 });

            migrationBuilder.CreateIndex(
                name: "ix_salvage_report_lines_line_id",
                table: "salvage_report_lines",
                column: "line_id");

            migrationBuilder.CreateIndex(
                name: "ix_salvage_report_lines_report_id_line_id",
                table: "salvage_report_lines",
                columns: new[] { "report_id", "line_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_salvage_reports_claim_estimate_id",
                table: "salvage_reports",
                column: "claim_estimate_id");

            migrationBuilder.CreateIndex(
                name: "ix_salvage_reports_job_id_number",
                table: "salvage_reports",
                columns: new[] { "job_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_salvage_reports_signed_document_id",
                table: "salvage_reports",
                column: "signed_document_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "salvage_report_lines");

            migrationBuilder.DropTable(
                name: "salvage_reports");

            migrationBuilder.DeleteData(
                table: "document_types",
                keyColumn: "id",
                keyValue: 8);
        }
    }
}
