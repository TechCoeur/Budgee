# Scheduled jobs (BG-33)

Budgee runs scheduled work inside the existing API process on Render. There is no separate worker service, cron service or message broker.

## How it works

- Each tenant with a wallet gets a row in `budgee.job_schedules` (a trigger on `wallets` registers it; the BG-33 migration backfills existing tenants). The row stores only the user id, timezone and next local run date.
- Every 30 seconds `ScheduledJobWorker` calls `budgee.enqueue_due_jobs()`. It creates at most one job per tenant, kind and **local calendar day** (`DedupKey` is unique), so repeated or concurrent scheduling is harmless.
- Workers claim jobs with `budgee.claim_scheduled_job(120)`: `FOR UPDATE SKIP LOCKED`, a 2-minute lease and a random lease token. A job whose lease expired is reclaimed and the attempt counts.
- The tenant work runs in a new DI scope as `budgee_api` with the job owner's RLS context. It goes through the same `IBudgetStore.Mutate` path as API writes: per-user advisory lock, deletion check, and an idempotency receipt keyed by the job id. A retry after a crash, or a second worker holding a reclaimed lease, replays the stored receipt and writes nothing twice.
- Only the current lease holder can complete, discard or fail a job. Failures back off exponentially (30 s, 60 s, 120 s, ... capped at 1 hour). After `MaxAttempts` (default 5) the job becomes a `dead` letter.

## Jobs

| Kind | Schedule | Effect |
|---|---|---|
| `daily_reminders` | Daily, tenant-local day | Creates in-app payment-due and shortage notices. See [reminders](reminders.md). |
| `weekly_report` | Offered daily, deduplicated per local Monday–Sunday week | Creates the immutable weekly snapshot for the last completed week. See [weekly reports](weekly-reports.md). |
| `recurrence_extension` | Daily, tenant-local day | Keeps recurring income, recurring expenses and debt minimums materialized to one year ahead. Adds only expected/unpaid dated events. Never confirms income, records payments or changes cash. Inactive income sources, cancelled expense series, one-off items, card purchase dues and paid-off debts are not extended. Writes one `RecurrenceHorizonExtended` audit event per extended series. |

## Privacy and deleted accounts

Queue rows hold ids, dates, counters and a short failure code (a rule code or exception type name). No amounts, names, messages, SQL or provider responses are stored or logged. Logs name the job id and kind, never the tenant id.

Jobs for an account with an `account_deletion_jobs` row are discarded at claim time, and a deletion requested while a job runs makes the tenant write fail with `ACCOUNT_DELETION_PENDING`, which discards the job. Deleted tenants are removed from `job_schedules`. Nothing is restored.

## Roles and configuration

Queue functions are `SECURITY DEFINER` and granted only to the existing unprivileged `budgee_deletion_worker` role (`ConnectionStrings__DeletionWorker`). The runtime `budgee_api` role has no access to the queue tables or functions; the runtime connection audit and `database/verify-runtime.sql` check this. If the worker role was created after the migration, rerun `database/grant-deletion-worker.sql`.

The worker stays off (one warning at startup) when `ConnectionStrings__DeletionWorker` is missing or unsafe, or when `ScheduledJobs__Enabled=false`.

## Operator checks

Run with the worker or owner credential:

```sql
SELECT * FROM budgee.scheduled_job_failures();   -- dead letters, newest first, no financial data
```

Owner-only overview:

```sql
SELECT "Kind", "Status", count(*) FROM budgee.scheduled_jobs GROUP BY 1, 2 ORDER BY 1, 2;
```

To retry a dead letter after fixing its cause, the owner can set `"Status" = 'pending', "Attempts" = 0, "NextAttemptAt" = now()` on that row. Do not delete queue rows: they are the record that a day's job already ran.

## Limits

- One API instance is expected on staging; several instances are safe (leases and receipts) but share the same 30-second cadence.
- A tenant with more than 5,000 income events or obligations hits the store's `RECORD_LIMIT` and the job dead-letters rather than partially extending.
