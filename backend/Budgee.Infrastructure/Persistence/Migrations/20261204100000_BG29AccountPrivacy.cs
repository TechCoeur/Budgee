using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Budgee.Infrastructure.Persistence.Migrations;

[DbContext(typeof(BudgeeDbContext))]
[Migration("20261204100000_BG29AccountPrivacy")]
public sealed class BG29AccountPrivacy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE budgee.privacy_consents (
                "UserId" uuid PRIMARY KEY,
                "NoticeVersion" text NOT NULL,
                "AcceptedAt" timestamptz NOT NULL
            );
            ALTER TABLE budgee.privacy_consents ENABLE ROW LEVEL SECURITY;
            ALTER TABLE budgee.privacy_consents FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON budgee.privacy_consents
                USING ("UserId"::text = current_setting('budgee.user_id', true))
                WITH CHECK ("UserId"::text = current_setting('budgee.user_id', true));
            REVOKE ALL ON budgee.privacy_consents FROM PUBLIC;

            -- Keep this tombstone after active data removal. Restore procedures must
            -- preserve/replay it before allowing traffic from a restored backup.
            CREATE TABLE budgee.account_deletion_jobs (
                "UserId" uuid PRIMARY KEY,
                "RequestedAt" timestamptz NOT NULL DEFAULT now(),
                "Phase" text NOT NULL DEFAULT 'pending',
                "Attempts" integer NOT NULL DEFAULT 0,
                "LeaseUntil" timestamptz,
                "CompletedAt" timestamptz,
                CONSTRAINT deletion_phase CHECK ("Phase" IN ('pending', 'provider_deleted', 'completed'))
            );
            REVOKE ALL ON budgee.account_deletion_jobs FROM PUBLIC;

            CREATE FUNCTION budgee.deletion_phase() RETURNS text LANGUAGE sql STABLE
                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
                SELECT "Phase" FROM budgee.account_deletion_jobs
                WHERE "UserId" = nullif(current_setting('budgee.user_id', true), '')::uuid
            $$;
            CREATE FUNCTION budgee.request_account_deletion() RETURNS text LANGUAGE plpgsql
                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
            DECLARE tenant uuid := nullif(current_setting('budgee.user_id', true), '')::uuid;
            DECLARE phase text;
            BEGIN
                IF tenant IS NULL OR tenant = '00000000-0000-0000-0000-000000000000'::uuid THEN
                    RAISE EXCEPTION 'A registered user is required';
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended(tenant::text, 0));
                INSERT INTO budgee.account_deletion_jobs ("UserId") VALUES (tenant)
                    ON CONFLICT ("UserId") DO NOTHING;
                SELECT "Phase" INTO phase FROM budgee.account_deletion_jobs WHERE "UserId" = tenant;
                RETURN phase;
            END $$;
            CREATE FUNCTION budgee.claim_account_deletion()
                RETURNS TABLE ("UserId" uuid, "Phase" text) LANGUAGE plpgsql
                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
            BEGIN
                RETURN QUERY
                UPDATE budgee.account_deletion_jobs j
                SET "LeaseUntil" = now() + interval '2 minutes', "Attempts" = j."Attempts" + 1
                WHERE j."UserId" = (
                    SELECT q."UserId" FROM budgee.account_deletion_jobs q
                    WHERE q."Phase" <> 'completed' AND (q."LeaseUntil" IS NULL OR q."LeaseUntil" < now())
                    ORDER BY q."RequestedAt" FOR UPDATE SKIP LOCKED LIMIT 1
                )
                RETURNING j."UserId", j."Phase";
            END $$;
            CREATE FUNCTION budgee.mark_provider_deleted(tenant uuid) RETURNS void LANGUAGE plpgsql
                SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
            BEGIN
                UPDATE budgee.account_deletion_jobs SET "Phase" = 'provider_deleted', "LeaseUntil" = NULL
                WHERE "UserId" = tenant AND "Phase" = 'pending';
            END $$;
            CREATE FUNCTION budgee.finish_account_deletion(tenant uuid) RETURNS void LANGUAGE plpgsql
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
                DELETE FROM budgee.payment_corrections WHERE "UserId" = tenant;
                DELETE FROM budgee.debt_balance_corrections WHERE "UserId" = tenant;
                DELETE FROM budgee.payments WHERE "UserId" = tenant;
                DELETE FROM budgee.obligations WHERE "UserId" = tenant;
                DELETE FROM budgee.debts WHERE "UserId" = tenant;
                DELETE FROM budgee.income_events WHERE "UserId" = tenant;
                DELETE FROM budgee.audit_events WHERE "UserId" = tenant;
                DELETE FROM budgee.mutation_receipts WHERE "UserId" = tenant;
                DELETE FROM budgee.savings_goals WHERE "UserId" = tenant;
                DELETE FROM budgee.wallets WHERE "UserId" = tenant;
                DELETE FROM budgee.privacy_consents WHERE "UserId" = tenant;
                UPDATE budgee.account_deletion_jobs SET "Phase" = 'completed', "LeaseUntil" = NULL,
                    "CompletedAt" = now() WHERE "UserId" = tenant;
            END $$;
            REVOKE ALL ON FUNCTION budgee.deletion_phase(), budgee.request_account_deletion(),
                budgee.claim_account_deletion(), budgee.mark_provider_deleted(uuid),
                budgee.finish_account_deletion(uuid) FROM PUBLIC;
            DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN
                GRANT SELECT, INSERT, UPDATE ON budgee.privacy_consents TO budgee_api;
                GRANT EXECUTE ON FUNCTION budgee.deletion_phase(), budgee.request_account_deletion() TO budgee_api;
            END IF;
            IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_deletion_worker') THEN
                GRANT USAGE ON SCHEMA budgee TO budgee_deletion_worker;
                GRANT EXECUTE ON FUNCTION budgee.claim_account_deletion(),
                    budgee.mark_provider_deleted(uuid), budgee.finish_account_deletion(uuid) TO budgee_deletion_worker;
            END IF; END $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Deletion tombstones must survive restore and rollback. Use a reviewed forward migration.");
}
