using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Web.Api.Database.Migrations
{
    /// <inheritdoc />
    public partial class Phase3A_ProblemDraftCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_problems_slug",
                schema: "public",
                table: "problems");

            migrationBuilder.AddColumn<Guid>(
                name: "draft_of_problem_id",
                schema: "public",
                table: "problems",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_problems_draft_of_problem_id",
                schema: "public",
                table: "problems",
                column: "draft_of_problem_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_problems_slug",
                schema: "public",
                table: "problems",
                column: "slug",
                unique: true,
                filter: "draft_of_problem_id IS NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_problems_problems_draft_of_problem_id",
                schema: "public",
                table: "problems",
                column: "draft_of_problem_id",
                principalSchema: "public",
                principalTable: "problems",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_problems_problems_draft_of_problem_id",
                schema: "public",
                table: "problems");

            migrationBuilder.DropIndex(
                name: "ix_problems_draft_of_problem_id",
                schema: "public",
                table: "problems");

            migrationBuilder.DropIndex(
                name: "ix_problems_slug",
                schema: "public",
                table: "problems");

            migrationBuilder.DropColumn(
                name: "draft_of_problem_id",
                schema: "public",
                table: "problems");

            migrationBuilder.CreateIndex(
                name: "ix_problems_slug",
                schema: "public",
                table: "problems",
                column: "slug",
                unique: true);
        }
    }
}
