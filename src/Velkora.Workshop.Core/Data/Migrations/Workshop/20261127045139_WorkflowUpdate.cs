using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class WorkflowUpdate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "categories",
                table: "jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "replaced_at",
                table: "job_documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "replaces_id",
                table: "job_documents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "revision_id",
                table: "job_documents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "paid_to",
                table: "expenses",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "reference",
                table: "expenses",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            // Existing jobs get the category of their one job type, plus personal work where customer's own work was added.
            migrationBuilder.Sql(@"UPDATE jobs SET categories = CASE job_type WHEN 'Insurance' THEN 1 WHEN 'Personal' THEN 2 WHEN 'Mechanical' THEN 4 ELSE 0 END;
UPDATE jobs j SET categories = categories | 2 WHERE job_type = 'Insurance' AND EXISTS (SELECT 1 FROM estimates e WHERE e.job_id = j.id AND e.paid_by_customer);
UPDATE jobs j SET categories = categories | 1 WHERE EXISTS (SELECT 1 FROM estimates e WHERE e.job_id = j.id AND e.is_claim);");

            migrationBuilder.AddCheckConstraint(
                name: "ck_job_categories",
                table: "jobs",
                sql: "categories BETWEEN 0 AND 7 AND (job_type = 'Repaint' OR categories > 0)");

            migrationBuilder.CreateIndex(
                name: "ix_job_documents_replaces_id",
                table: "job_documents",
                column: "replaces_id",
                unique: true,
                filter: "replaces_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_job_documents_revision_id",
                table: "job_documents",
                column: "revision_id");

            migrationBuilder.AddForeignKey(
                name: "fk_job_documents_job_documents_replaces_id",
                table: "job_documents",
                column: "replaces_id",
                principalTable: "job_documents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_job_documents_revisions_revision_id",
                table: "job_documents",
                column: "revision_id",
                principalTable: "revisions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_job_documents_job_documents_replaces_id",
                table: "job_documents");

            migrationBuilder.DropForeignKey(
                name: "fk_job_documents_revisions_revision_id",
                table: "job_documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_job_categories",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "ix_job_documents_replaces_id",
                table: "job_documents");

            migrationBuilder.DropIndex(
                name: "ix_job_documents_revision_id",
                table: "job_documents");

            migrationBuilder.DropColumn(
                name: "categories",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "replaced_at",
                table: "job_documents");

            migrationBuilder.DropColumn(
                name: "replaces_id",
                table: "job_documents");

            migrationBuilder.DropColumn(
                name: "revision_id",
                table: "job_documents");

            migrationBuilder.DropColumn(
                name: "paid_to",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "reference",
                table: "expenses");
        }
    }
}
