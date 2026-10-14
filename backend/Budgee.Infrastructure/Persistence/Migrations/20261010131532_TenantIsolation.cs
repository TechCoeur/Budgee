using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Budgee.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantIsolation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "wallets", "income_events", "debts", "obligations", "payments", "audit_events", "mutation_receipts" })
            {
                migrationBuilder.Sql($"ALTER TABLE budgee.{table} ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.{table} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON budgee.{table} USING (\"UserId\"::text = current_setting('budgee.user_id', true)) WITH CHECK (\"UserId\"::text = current_setting('budgee.user_id', true));");
                migrationBuilder.Sql($"REVOKE ALL ON budgee.{table} FROM PUBLIC;");
            }
            migrationBuilder.Sql("REVOKE ALL ON SCHEMA budgee FROM PUBLIC;");
            migrationBuilder.Sql(@"
                DO $$ BEGIN
                  IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN
                    GRANT USAGE ON SCHEMA budgee TO budgee_api;
                    GRANT SELECT, INSERT, UPDATE ON budgee.wallets, budgee.income_events, budgee.debts, budgee.obligations TO budgee_api;
                    GRANT SELECT, INSERT ON budgee.payments, budgee.audit_events, budgee.mutation_receipts TO budgee_api;
                  END IF;
                END $$;");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "wallets", "income_events", "debts", "obligations", "payments", "audit_events", "mutation_receipts" })
                migrationBuilder.Sql($"DROP POLICY tenant_isolation ON budgee.{table}; ALTER TABLE budgee.{table} DISABLE ROW LEVEL SECURITY;");

        }
    }
}
