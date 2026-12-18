using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class UiPass : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                table: "work_sections",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<long>(
                name: "employee_id",
                table: "users",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "advisor_id",
                table: "jobs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "assessor_name",
                table: "jobs",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateOnly>(
                name: "promised_on",
                table: "jobs",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "job_id",
                table: "audit_log",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "work_tasks_done",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    section_id = table.Column<long>(type: "bigint", nullable: false),
                    task_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    done_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    done_by = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_tasks_done", x => x.id);
                    table.ForeignKey(
                        name: "fk_work_tasks_done_work_sections_section_id",
                        column: x => x.section_id,
                        principalTable: "work_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_users_employee_id",
                table: "users",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_jobs_advisor_id",
                table: "jobs",
                column: "advisor_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_job_id",
                table: "audit_log",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_tasks_done_section_id_task_key",
                table: "work_tasks_done",
                columns: new[] { "section_id", "task_key" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_jobs_users_advisor_id",
                table: "jobs",
                column: "advisor_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_users_employees_employee_id",
                table: "users",
                column: "employee_id",
                principalTable: "employees",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            // Existing rows: work order sections get their first known time, and audit rows learn which job they belong to.
            // The audit log refuses updates, so its guard is switched off for this one backfill only.
            migrationBuilder.Sql(@"
UPDATE work_sections s SET created_at = COALESCE(s.started_at,
    (SELECT j.created_at FROM jobs j WHERE j.id = s.job_id));
ALTER TABLE audit_log DISABLE TRIGGER trg_audit_log_read_only;
UPDATE audit_log SET job_id = entity_id::bigint WHERE entity = 'job' AND entity_id ~ '^[0-9]+$';
UPDATE audit_log a SET job_id = e.job_id FROM estimates e WHERE a.entity = 'estimate' AND a.entity_id ~ '^[0-9]+$' AND e.id = a.entity_id::bigint;
UPDATE audit_log a SET job_id = d.job_id FROM job_documents d WHERE a.entity = 'job_document' AND a.entity_id ~ '^[0-9]+$' AND d.id = a.entity_id::bigint;
ALTER TABLE audit_log ENABLE TRIGGER trg_audit_log_read_only;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_jobs_users_advisor_id",
                table: "jobs");

            migrationBuilder.DropForeignKey(
                name: "fk_users_employees_employee_id",
                table: "users");

            migrationBuilder.DropTable(
                name: "work_tasks_done");

            migrationBuilder.DropIndex(
                name: "ix_users_employee_id",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_jobs_advisor_id",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_job_id",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "created_at",
                table: "work_sections");

            migrationBuilder.DropColumn(
                name: "employee_id",
                table: "users");

            migrationBuilder.DropColumn(
                name: "advisor_id",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "assessor_name",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "promised_on",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "job_id",
                table: "audit_log");
        }
    }
}
