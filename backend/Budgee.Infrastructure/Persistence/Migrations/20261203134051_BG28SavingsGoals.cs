using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BG28SavingsGoals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "savings_goals",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TargetMinor = table.Column<long>(type: "bigint", nullable: false),
                    TargetOn = table.Column<DateOnly>(type: "date", nullable: true),
                    PlannedMinor = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_savings_goals", x => x.Id);
                    table.UniqueConstraint("AK_savings_goals_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("savings_goal_amounts", "\"TargetMinor\" > 0 AND \"PlannedMinor\" >= 0 AND \"PlannedMinor\" <= \"TargetMinor\"");
                });

            migrationBuilder.CreateTable(
                name: "savings_contributions",
                schema: "budgee",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    PlannedConsumedMinor = table.Column<long>(type: "bigint", nullable: false),
                    OriginalContributionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_savings_contributions", x => x.Id);
                    table.UniqueConstraint("AK_savings_contributions_UserId_Id", x => new { x.UserId, x.Id });
                    table.CheckConstraint("savings_contribution_amounts", "\"AmountMinor\" <> 0 AND \"PlannedConsumedMinor\" >= 0 AND \"PlannedConsumedMinor\" <= abs(\"AmountMinor\")");
                    table.ForeignKey(
                        name: "FK_savings_contributions_savings_contributions_UserId_Original~",
                        columns: x => new { x.UserId, x.OriginalContributionId },
                        principalSchema: "budgee",
                        principalTable: "savings_contributions",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_savings_contributions_savings_goals_UserId_GoalId",
                        columns: x => new { x.UserId, x.GoalId },
                        principalSchema: "budgee",
                        principalTable: "savings_goals",
                        principalColumns: new[] { "UserId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_savings_contributions_UserId",
                schema: "budgee",
                table: "savings_contributions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_savings_contributions_UserId_GoalId",
                schema: "budgee",
                table: "savings_contributions",
                columns: new[] { "UserId", "GoalId" });

            migrationBuilder.CreateIndex(
                name: "IX_savings_contributions_UserId_OriginalContributionId",
                schema: "budgee",
                table: "savings_contributions",
                columns: new[] { "UserId", "OriginalContributionId" });

            migrationBuilder.CreateIndex(
                name: "IX_savings_goals_UserId",
                schema: "budgee",
                table: "savings_goals",
                column: "UserId");

            foreach (var table in new[] { "savings_goals", "savings_contributions" })
            {
                migrationBuilder.Sql($"ALTER TABLE budgee.{table} ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.{table} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON budgee.{table} USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
                migrationBuilder.Sql($"REVOKE ALL ON budgee.{table} FROM PUBLIC;");
            }
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT, UPDATE ON budgee.savings_goals TO budgee_api; GRANT SELECT, INSERT ON budgee.savings_contributions TO budgee_api; END IF; END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Savings contributions are immutable financial records. Restore a reviewed backup instead of dropping their history.");
        }
    }
}
