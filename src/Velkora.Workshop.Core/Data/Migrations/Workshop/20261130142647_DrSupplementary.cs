using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Velkora.Workshop.Core.Data.Migrations.Workshop
{
    /// <inheritdoc />
    public partial class DrSupplementary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "quote_address",
                table: "profile",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "quote_email",
                table: "profile",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "quote_footer",
                table: "profile",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "quote_name",
                table: "profile",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "quote_phone",
                table: "profile",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "quote_reg_no",
                table: "profile",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "quote_no",
                table: "part_quotations",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_dr",
                table: "estimates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "moved_to_dr",
                table: "estimate_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "report",
                table: "estimate_lines",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "source_line_id",
                table: "estimate_lines",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_part_quotations_quote_no",
                table: "part_quotations",
                column: "quote_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_estimate_lines_source_line_id",
                table: "estimate_lines",
                column: "source_line_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_estimate_lines_estimate_lines_source_line_id",
                table: "estimate_lines",
                column: "source_line_id",
                principalTable: "estimate_lines",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION line_locked_guard() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  -- The only change allowed on an assessed line: it is marked as moved to the DR supplementary, nothing else.
  IF TG_OP = 'UPDATE' AND NOT OLD.moved_to_dr AND NEW.moved_to_dr
     AND (OLD.estimate_id, OLD.line_no, OLD.section, OLD.description, OLD.basis, OLD.quantity, OLD.amount, OLD.panel_id, OLD.panel_work, OLD.report, OLD.source_line_id)
         IS NOT DISTINCT FROM
         (NEW.estimate_id, NEW.line_no, NEW.section, NEW.description, NEW.basis, NEW.quantity, NEW.amount, NEW.panel_id, NEW.panel_work, NEW.report, NEW.source_line_id) THEN
    RETURN NEW;
  END IF;
  IF EXISTS (SELECT 1 FROM revision_decisions d JOIN revisions r ON r.id = d.revision_id
             WHERE d.line_id = OLD.id AND r.is_locked) THEN
    RAISE EXCEPTION 'an estimate line that has been through the assessor can not be changed';
  END IF;
  RETURN COALESCE(NEW, OLD);
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION line_locked_guard() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF EXISTS (SELECT 1 FROM revision_decisions d JOIN revisions r ON r.id = d.revision_id
             WHERE d.line_id = OLD.id AND r.is_locked) THEN
    RAISE EXCEPTION 'an estimate line that has been through the assessor can not be changed';
  END IF;
  RETURN COALESCE(NEW, OLD);
END $$;
");
            migrationBuilder.DropForeignKey(
                name: "fk_estimate_lines_estimate_lines_source_line_id",
                table: "estimate_lines");

            migrationBuilder.DropIndex(
                name: "ix_part_quotations_quote_no",
                table: "part_quotations");

            migrationBuilder.DropIndex(
                name: "ix_estimate_lines_source_line_id",
                table: "estimate_lines");

            migrationBuilder.DropColumn(
                name: "quote_address",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "quote_email",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "quote_footer",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "quote_name",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "quote_phone",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "quote_reg_no",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "quote_no",
                table: "part_quotations");

            migrationBuilder.DropColumn(
                name: "is_dr",
                table: "estimates");

            migrationBuilder.DropColumn(
                name: "moved_to_dr",
                table: "estimate_lines");

            migrationBuilder.DropColumn(
                name: "report",
                table: "estimate_lines");

            migrationBuilder.DropColumn(
                name: "source_line_id",
                table: "estimate_lines");
        }
    }
}
