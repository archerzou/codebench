using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Web.Api.Database.Migrations
{
    /// <inheritdoc />
    public partial class Phase2_Submissions_Outbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "submissions",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    problem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    problem_version = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    code = table.Column<string>(type: "character varying(64000)", maxLength: 64000, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    verdict = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    compiler_output = table.Column<string>(type: "character varying(16000)", maxLength: 16000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    graded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submissions", x => x.id);
                    table.CheckConstraint("ck_submissions_final_has_time", "(status IN ('Graded', 'Failed')) = (graded_at IS NOT NULL)");
                    table.CheckConstraint("ck_submissions_problem_version_positive", "problem_version >= 1");
                    table.CheckConstraint("ck_submissions_submit_has_user", "kind <> 'Submit' OR user_id IS NOT NULL");
                    table.CheckConstraint("ck_submissions_verdict_iff_graded", "(status = 'Graded') = (verdict IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_submissions_problems_problem_id",
                        column: x => x.problem_id,
                        principalSchema: "public",
                        principalTable: "problems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_submissions_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_problem_progress",
                schema: "public",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    problem_id = table.Column<Guid>(type: "uuid", nullable: false),
                    best_verdict = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    solved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_problem_progress", x => new { x.user_id, x.problem_id });
                    table.CheckConstraint("ck_user_problem_progress_attempts_positive", "attempts >= 1");
                    table.CheckConstraint("ck_user_problem_progress_solved_means_accepted", "solved_at IS NULL OR best_verdict = 'Accepted'");
                    table.ForeignKey(
                        name: "fk_user_problem_progress_problems_problem_id",
                        column: x => x.problem_id,
                        principalSchema: "public",
                        principalTable: "problems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_user_problem_progress_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "submission_test_results",
                schema: "public",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    test_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_hidden = table.Column<bool>(type: "boolean", nullable: false),
                    passed = table.Column<bool>(type: "boolean", nullable: false),
                    elapsed_micros = table.Column<long>(type: "bigint", nullable: false),
                    allocated_bytes = table.Column<long>(type: "bigint", nullable: false),
                    message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    details_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_test_results", x => new { x.submission_id, x.test_name });
                    table.CheckConstraint("ck_submission_test_results_measures_non_negative", "elapsed_micros >= 0 AND allocated_bytes >= 0");
                    table.ForeignKey(
                        name: "fk_submission_test_results_submissions_submission_id",
                        column: x => x.submission_id,
                        principalSchema: "public",
                        principalTable: "submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "public",
                table: "outbox_messages",
                column: "occurred_at",
                filter: "processed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_submissions_problem_id",
                schema: "public",
                table: "submissions",
                column: "problem_id");

            migrationBuilder.CreateIndex(
                name: "ix_submissions_user_id_created_at",
                schema: "public",
                table: "submissions",
                columns: new[] { "user_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_user_problem_progress_problem_id",
                schema: "public",
                table: "user_problem_progress",
                column: "problem_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "public");

            migrationBuilder.DropTable(
                name: "submission_test_results",
                schema: "public");

            migrationBuilder.DropTable(
                name: "user_problem_progress",
                schema: "public");

            migrationBuilder.DropTable(
                name: "submissions",
                schema: "public");
        }
    }
}
