using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Budgee.Infrastructure.Persistence.Migrations;

// Staging and production share one database for now. Each account is stamped once, by the first
// API that serves it, as staging (IsStaging = true) or production. Every Budgee record belongs to
// one account, so the account flag marks all of its data. Accounts that exist when this migration
// runs are production. The runtime role may read and add the stamp, never change or delete it.
[DbContext(typeof(BudgeeDbContext))]
[Migration("20261216150000_AccountEnvironment")]
public sealed class AccountEnvironment : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE budgee.account_environments (
                "UserId" uuid PRIMARY KEY,
                "IsStaging" boolean NOT NULL,
                "CreatedAt" timestamptz NOT NULL DEFAULT now()
            );
            ALTER TABLE budgee.account_environments ENABLE ROW LEVEL SECURITY; ALTER TABLE budgee.account_environments FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON budgee.account_environments USING ("UserId"::text = current_setting('budgee.user_id', true)) WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));
            REVOKE ALL ON budgee.account_environments FROM PUBLIC;
            DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN GRANT SELECT, INSERT ON budgee.account_environments TO budgee_api; END IF; END $$;
            """);
        // Existing Supabase accounts are production. FORCE RLS hides other tenants' rows from the owner,
        // so the backfill reads auth.users (Supabase only; local and test databases have no auth schema)
        // and inserts through a short-lived tenant setting per account.
        migrationBuilder.Sql("""
            DO $$
            DECLARE account uuid;
            BEGIN
                IF to_regclass('auth.users') IS NULL THEN RETURN; END IF;
                FOR account IN EXECUTE 'SELECT id FROM auth.users' LOOP
                    PERFORM set_config('budgee.user_id', account::text, true);
                    INSERT INTO budgee.account_environments ("UserId", "IsStaging") VALUES (account, false)
                    ON CONFLICT ("UserId") DO NOTHING;
                END LOOP;
                PERFORM set_config('budgee.user_id', '', true);
            END $$;
            """);
        // Account deletion also removes the environment stamp.
        migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION budgee.finish_account_deletion(tenant uuid) RETURNS void LANGUAGE plpgsql
                                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
                            DECLARE removed integer;
                            BEGIN
                                PERFORM pg_advisory_xact_lock(hashtextextended(tenant::text, 0));
                                IF EXISTS (SELECT 1 FROM budgee.account_deletion_jobs
                                    WHERE "UserId" = tenant AND "Phase" = 'completed') THEN
                                    RETURN;
                                END IF;
                                IF NOT EXISTS (SELECT 1 FROM budgee.account_deletion_jobs
                                    WHERE "UserId" = tenant AND "Phase" = 'provider_deleted') THEN
                                    RAISE EXCEPTION 'Provider deletion must finish first';
                                END IF;
                                PERFORM set_config('budgee.user_id', tenant::text, true);
                                -- Corrections reference earlier contributions with RESTRICT FKs.
                                -- Remove leaves first, so one tenant's chain is deleted safely.
                                LOOP
                                    DELETE FROM budgee.savings_contributions s WHERE s."UserId" = tenant
                                      AND NOT EXISTS (SELECT 1 FROM budgee.savings_contributions child
                                        WHERE child."UserId" = tenant AND child."OriginalContributionId" = s."Id");
                                    GET DIAGNOSTICS removed = ROW_COUNT;
                                    EXIT WHEN removed = 0;
                                END LOOP;
                                IF EXISTS (SELECT 1 FROM budgee.savings_contributions WHERE "UserId" = tenant) THEN
                                    RAISE EXCEPTION 'Contribution dependency remains';
                                END IF;
                                LOOP
                                    DELETE FROM budgee.card_entries e WHERE e."UserId" = tenant
                                      AND NOT EXISTS (SELECT 1 FROM budgee.card_entries child
                                        WHERE child."UserId" = tenant AND child."OriginalEntryId" = e."Id");
                                    GET DIAGNOSTICS removed = ROW_COUNT;
                                    EXIT WHEN removed = 0;
                                END LOOP;
                                IF EXISTS (SELECT 1 FROM budgee.card_entries WHERE "UserId" = tenant) THEN
                                    RAISE EXCEPTION 'Card entry dependency remains';
                                END IF;
                                DELETE FROM budgee.cards WHERE "UserId" = tenant;
                                DELETE FROM budgee.planned_payments WHERE "UserId" = tenant;
                                DELETE FROM budgee.payment_corrections WHERE "UserId" = tenant;
                                DELETE FROM budgee.debt_balance_corrections WHERE "UserId" = tenant;
                                DELETE FROM budgee.payments WHERE "UserId" = tenant;
                                DELETE FROM budgee.obligations WHERE "UserId" = tenant;
                                DELETE FROM budgee.debts WHERE "UserId" = tenant;
                                DELETE FROM budgee.income_events WHERE "UserId" = tenant;
                                DELETE FROM budgee.audit_events WHERE "UserId" = tenant;
                                DELETE FROM budgee.mutation_receipts WHERE "UserId" = tenant;
                                DELETE FROM budgee.savings_goals WHERE "UserId" = tenant;
                                DELETE FROM budgee.weekly_reports WHERE "UserId" = tenant;
                                DELETE FROM budgee.in_app_notices WHERE "UserId" = tenant;
                                DELETE FROM budgee.reminder_settings WHERE "UserId" = tenant;
                                DELETE FROM budgee.milestones WHERE "UserId" = tenant;
                                DELETE FROM budgee.milestone_settings WHERE "UserId" = tenant;
                                DELETE FROM budgee.wallets WHERE "UserId" = tenant;
                                DELETE FROM budgee.privacy_consents WHERE "UserId" = tenant;
                                DELETE FROM budgee.ai_consents WHERE "UserId" = tenant;
                                DELETE FROM budgee.mfa_challenges WHERE "UserId" = tenant;
                                DELETE FROM budgee.auth_sessions WHERE "UserId" = tenant;
                                DELETE FROM budgee.user_security WHERE "UserId" = tenant;
                                DELETE FROM budgee.account_environments WHERE "UserId" = tenant;
                                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                                    "CompletedAt" = now() WHERE "UserId" = tenant;
                            END $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Use a reviewed forward migration.");
}
