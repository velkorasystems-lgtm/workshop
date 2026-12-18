using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class WorkerAdvances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pay_basis",
                table: "employees",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "PerJob");

            migrationBuilder.CreateTable(
                name: "worker_advances",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    expense_id = table.Column<long>(type: "bigint", nullable: false),
                    job_id = table.Column<long>(type: "bigint", nullable: true),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    recovered = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_worker_advances", x => x.id);
                    table.CheckConstraint("ck_advance_recovered", "amount > 0 AND recovered >= 0 AND recovered <= amount");
                    table.ForeignKey(
                        name: "fk_worker_advances_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_worker_advances_expenses_expense_id",
                        column: x => x.expense_id,
                        principalTable: "expenses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_worker_advances_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "accounts",
                columns: new[] { "code", "is_system", "name", "type" },
                values: new object[] { 1400, true, "Advances to workers", "Asset" });

            migrationBuilder.CreateIndex(
                name: "ix_worker_advances_employee_id",
                table: "worker_advances",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_worker_advances_expense_id",
                table: "worker_advances",
                column: "expense_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_worker_advances_job_id",
                table: "worker_advances",
                column: "job_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "worker_advances");

            migrationBuilder.DeleteData(
                table: "accounts",
                keyColumn: "code",
                keyValue: 1400);

            migrationBuilder.DropColumn(
                name: "pay_basis",
                table: "employees");
        }
    }
}
