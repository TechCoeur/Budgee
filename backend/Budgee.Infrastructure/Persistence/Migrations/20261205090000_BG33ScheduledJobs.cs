using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Budgee.Infrastructure.Persistence.Migrations;

// BG-33: durable scheduled jobs. Queue rows hold only identifiers, dates, counters and
// a short failure code: never amounts, names or provider responses. The runtime API
// role gets no access; the existing unprivileged background worker role calls the
// SECURITY DEFINER functions below, while tenant work itself runs as budgee_api
// under the job owner's RLS context.
[DbContext(typeof(BudgeeDbContext))]
[Migration("20261205090000_BG33ScheduledJobs")]
public sealed class BG33ScheduledJobs : Migration
{
    public const string Sql = """
        CREATE TABLE budgee.job_schedules (
            "UserId" uuid PRIMARY KEY,
            "Timezone" text NOT NULL DEFAULT 'Asia/Manila',
            "NextDailyOn" date NOT NULL DEFAULT DATE '2000-01-01'
        );
        REVOKE ALL ON budgee.job_schedules FROM PUBLIC;

        CREATE TABLE budgee.scheduled_jobs (
            "Id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            "Kind" text NOT NULL,
            "DedupKey" text NOT NULL UNIQUE,
            "UserId" uuid NOT NULL,
            "RunOn" date NOT NULL,
            "Status" text NOT NULL DEFAULT 'pending',
            "Attempts" integer NOT NULL DEFAULT 0,
            "MaxAttempts" integer NOT NULL DEFAULT 5,
            "NextAttemptAt" timestamptz NOT NULL DEFAULT now(),
            "LeaseToken" uuid,
            "LeaseUntil" timestamptz,
            "LastErrorCode" text,
            "CreatedAt" timestamptz NOT NULL DEFAULT now(),
            "FinishedAt" timestamptz,
            CONSTRAINT scheduled_job_status CHECK ("Status" IN ('pending', 'running', 'succeeded', 'dead', 'discarded')),
            CONSTRAINT scheduled_job_kind CHECK ("Kind" ~ '^[a-z_]{1,40}$'),
            CONSTRAINT scheduled_job_error CHECK ("LastErrorCode" IS NULL OR "LastErrorCode" ~ '^[A-Za-z0-9_.]{1,80}$'),
            CONSTRAINT scheduled_job_attempts CHECK ("Attempts" >= 0 AND "MaxAttempts" BETWEEN 1 AND 20)
        );
        CREATE INDEX scheduled_jobs_ready ON budgee.scheduled_jobs ("NextAttemptAt")
            WHERE "Status" IN ('pending', 'running');
        CREATE INDEX scheduled_jobs_user ON budgee.scheduled_jobs ("UserId");
        REVOKE ALL ON budgee.scheduled_jobs FROM PUBLIC;

        -- Register every tenant that has a wallet. The trigger runs as the definer so
        -- the runtime role never needs direct access to the schedule table.
        CREATE FUNCTION budgee.register_job_schedule() RETURNS trigger LANGUAGE plpgsql
            SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
        BEGIN
            INSERT INTO budgee.job_schedules ("UserId", "Timezone") VALUES (NEW."UserId", NEW."Timezone")
                ON CONFLICT ("UserId") DO UPDATE SET "Timezone" = EXCLUDED."Timezone";
            RETURN NEW;
        END $$;
        REVOKE ALL ON FUNCTION budgee.register_job_schedule() FROM PUBLIC;
        CREATE TRIGGER wallet_job_schedule AFTER INSERT OR UPDATE OF "Timezone" ON budgee.wallets
            FOR EACH ROW EXECUTE FUNCTION budgee.register_job_schedule();

        -- Backfill existing tenants. FORCE RLS also binds the owner, so lift it only
        -- inside this transaction; the ACCESS EXCLUSIVE lock blocks other sessions.
        ALTER TABLE budgee.wallets NO FORCE ROW LEVEL SECURITY;
        INSERT INTO budgee.job_schedules ("UserId", "Timezone")
            SELECT "UserId", "Timezone" FROM budgee.wallets ON CONFLICT DO NOTHING;
        ALTER TABLE budgee.wallets FORCE ROW LEVEL SECURITY;

        -- Create each tenant's daily jobs once per local calendar day. The unique
        -- dedup key makes concurrent or repeated scheduling harmless.
        CREATE FUNCTION budgee.enqueue_due_jobs() RETURNS integer LANGUAGE plpgsql
            SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
        DECLARE created integer := 0; added integer; s record; local_today date;
        BEGIN
            DELETE FROM budgee.job_schedules js USING budgee.account_deletion_jobs d
                WHERE d."UserId" = js."UserId";
            FOR s IN SELECT * FROM budgee.job_schedules
                     WHERE "NextDailyOn" <= (now() AT TIME ZONE "Timezone")::date
                     FOR UPDATE SKIP LOCKED LOOP
                local_today := (now() AT TIME ZONE s."Timezone")::date;
                INSERT INTO budgee.scheduled_jobs ("Kind", "DedupKey", "UserId", "RunOn")
                    VALUES ('recurrence_extension', 'recurrence_extension:' || s."UserId" || ':' || local_today, s."UserId", local_today)
                    ON CONFLICT ("DedupKey") DO NOTHING;
                GET DIAGNOSTICS added = ROW_COUNT;
                created := created + added;
                UPDATE budgee.job_schedules SET "NextDailyOn" = local_today + 1 WHERE "UserId" = s."UserId";
            END LOOP;
            RETURN created;
        END $$;

        -- Claim one ready job with a fresh lease. An expired lease is reclaimed, which
        -- counts as an attempt; jobs for accounts in deletion are discarded unrun.
        CREATE FUNCTION budgee.claim_scheduled_job(lease_seconds integer)
            RETURNS TABLE ("Id" uuid, "Kind" text, "UserId" uuid, "RunOn" date, "LeaseToken" uuid, "Attempts" integer)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
        DECLARE job budgee.scheduled_jobs;
        BEGIN
            IF lease_seconds NOT BETWEEN 10 AND 3600 THEN RAISE EXCEPTION 'Unsupported lease'; END IF;
            LOOP
                SELECT * INTO job FROM budgee.scheduled_jobs q
                WHERE (q."Status" = 'pending' AND q."NextAttemptAt" <= now())
                   OR (q."Status" = 'running' AND q."LeaseUntil" < now())
                ORDER BY q."NextAttemptAt" FOR UPDATE SKIP LOCKED LIMIT 1;
                IF NOT FOUND THEN RETURN; END IF;
                IF EXISTS (SELECT 1 FROM budgee.account_deletion_jobs d WHERE d."UserId" = job."UserId") THEN
                    UPDATE budgee.scheduled_jobs SET "Status" = 'discarded', "LeaseToken" = NULL, "LeaseUntil" = NULL,
                        "LastErrorCode" = 'ACCOUNT_DELETED', "FinishedAt" = now() WHERE scheduled_jobs."Id" = job."Id";
                    CONTINUE;
                END IF;
                IF job."Attempts" >= job."MaxAttempts" THEN
                    -- A worker died holding the final attempt.
                    UPDATE budgee.scheduled_jobs SET "Status" = 'dead', "LeaseToken" = NULL, "LeaseUntil" = NULL,
                        "LastErrorCode" = 'LEASE_EXPIRED', "FinishedAt" = now() WHERE scheduled_jobs."Id" = job."Id";
                    CONTINUE;
                END IF;
                RETURN QUERY UPDATE budgee.scheduled_jobs j
                    SET "Status" = 'running', "Attempts" = j."Attempts" + 1, "LeaseToken" = gen_random_uuid(),
                        "LeaseUntil" = now() + make_interval(secs => lease_seconds)
                    WHERE j."Id" = job."Id"
                    RETURNING j."Id", j."Kind", j."UserId", j."RunOn", j."LeaseToken", j."Attempts";
                RETURN;
            END LOOP;
        END $$;

        -- Only the current lease holder can finish a job; a stale worker's result is ignored.
        CREATE FUNCTION budgee.complete_scheduled_job(job_id uuid, lease uuid) RETURNS boolean
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
        BEGIN
            UPDATE budgee.scheduled_jobs SET "Status" = 'succeeded', "LeaseToken" = NULL, "LeaseUntil" = NULL,
                "LastErrorCode" = NULL, "FinishedAt" = now()
            WHERE "Id" = job_id AND "LeaseToken" = lease AND "Status" = 'running';
            RETURN FOUND;
        END $$;

        CREATE FUNCTION budgee.discard_scheduled_job(job_id uuid, lease uuid, reason text) RETURNS boolean
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
        BEGIN
            UPDATE budgee.scheduled_jobs SET "Status" = 'discarded', "LeaseToken" = NULL, "LeaseUntil" = NULL,
                "LastErrorCode" = reason, "FinishedAt" = now()
            WHERE "Id" = job_id AND "LeaseToken" = lease AND "Status" = 'running';
            RETURN FOUND;
        END $$;

        -- Exponential backoff (30s, 60s, 120s ... capped at 1h). Exhausted jobs become
        -- dead letters that operators can list with budgee.scheduled_job_failures().
        CREATE FUNCTION budgee.fail_scheduled_job(job_id uuid, lease uuid, error_code text) RETURNS text
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
        DECLARE outcome text;
        BEGIN
            UPDATE budgee.scheduled_jobs j SET
                "Status" = CASE WHEN j."Attempts" >= j."MaxAttempts" THEN 'dead' ELSE 'pending' END,
                "NextAttemptAt" = now() + least(interval '1 hour', interval '30 seconds' * power(2, greatest(j."Attempts" - 1, 0))),
                "FinishedAt" = CASE WHEN j."Attempts" >= j."MaxAttempts" THEN now() END,
                "LeaseToken" = NULL, "LeaseUntil" = NULL, "LastErrorCode" = error_code
            WHERE j."Id" = job_id AND j."LeaseToken" = lease AND j."Status" = 'running'
            RETURNING j."Status" INTO outcome;
            RETURN coalesce(outcome, 'stale');
        END $$;

        CREATE FUNCTION budgee.scheduled_job_failures()
            RETURNS TABLE ("Id" uuid, "Kind" text, "RunOn" date, "Attempts" integer, "LastErrorCode" text, "FinishedAt" timestamptz)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, budgee AS $$
            SELECT "Id", "Kind", "RunOn", "Attempts", "LastErrorCode", "FinishedAt"
            FROM budgee.scheduled_jobs WHERE "Status" = 'dead' ORDER BY "FinishedAt" DESC LIMIT 200
        $$;

        REVOKE ALL ON FUNCTION budgee.enqueue_due_jobs(), budgee.claim_scheduled_job(integer),
            budgee.complete_scheduled_job(uuid, uuid), budgee.discard_scheduled_job(uuid, uuid, text),
            budgee.fail_scheduled_job(uuid, uuid, text), budgee.scheduled_job_failures() FROM PUBLIC;
        DO $$ BEGIN IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_deletion_worker') THEN
            GRANT EXECUTE ON FUNCTION budgee.enqueue_due_jobs(), budgee.claim_scheduled_job(integer),
                budgee.complete_scheduled_job(uuid, uuid), budgee.discard_scheduled_job(uuid, uuid, text),
                budgee.fail_scheduled_job(uuid, uuid, text), budgee.scheduled_job_failures() TO budgee_deletion_worker;
        END IF; END $$;
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Scheduled job history is operational evidence. Use a reviewed forward migration.");
}
