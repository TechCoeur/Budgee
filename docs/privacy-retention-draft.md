# Budgee privacy and retention proposal (BG-29)

Status: **draft for product/legal/operator review before beta**. Do not present this as a published privacy notice or a completed deletion guarantee.

## Collection and consent

Budgee uses an email/password identity and user-entered wallet settings, income, obligations, debts, payments, corrections, savings goals and accepted plans to calculate an online-first budget. PHP and Asia/Manila are the release-one defaults. No bank account connection or automatic transfer is implemented. The client requests acknowledgment of notice version `2026-12-04-draft-1` before financial onboarding; the server stores the latest version and UTC acceptance instant. The notice text and version require product/legal approval before beta. The API gates financial routes on this version, while export and deletion remain accessible without acknowledgment.

The API keeps mutation receipts and audit events to explain financial changes and retry outcomes. Operational logs should contain request IDs, operation names, status, duration and safe error codes, never JWTs, passwords, financial values, debt names or raw bodies. Avoid collecting device analytics until a separate consented, content-free metric plan is approved.

## Export

An authenticated export contains the tenant's wallet preferences, income events, debts, obligations, payments, corrections, savings goals and contributions, audit/accepted-plan snapshots and latest privacy acknowledgment in versioned JSON. `GET /api/v1/me/export` uses `schemaVersion: 1` and a repeatable-read snapshot with `Cache-Control: no-store`. The client shows JSON only after a deliberate action and does not copy it automatically or write it into unencrypted app storage. Internal mutation receipt fingerprints and provider tokens are excluded. Cross-tenant provider testing remains to be completed.

## Deletion and retention decision needed

The proposed flow verifies the password directly with Supabase Auth, checks the returned user ID against the authenticated bearer, requires typed `DELETE`, and creates a durable job under the same advisory lock as financial mutations. The API rejects financial requests for pending or completed users. A separate least-privilege database worker role claims jobs, deletes the Supabase Auth user (including provider-managed sessions), then deletes active tenant records and privacy acknowledgment in one database transaction. A provider/database failure leaves the job retryable; a completed UUID tombstone remains for restore reconciliation. The current schema has no notification subscriptions or separate app tokens. Opening or cancelling the dialog does not make a request. **The provider, database and device tests have not run; this is not a verified deletion guarantee.**

Set an explicit maximum for active deletion completion and backup expiry after examining the actual Supabase/Render backup configuration. Restored backups must replay pending/completed deletion tombstones before serving traffic to avoid resurrecting deleted data. Audit and support retention, legal requests and the contact channel need a separate review. Do not claim immediate removal from backups or a statutory deadline without verified policy and provider evidence.

## Operator setup and release gate

1. Run `database/bootstrap-deletion-worker.sql` as the schema owner; assign its password through protected operator tooling. Keep this login separate from `budgee_api` and the migration owner.
2. Apply EF migration `20261204100000_BG29AccountPrivacy` as owner. If the worker role was created afterward, run `database/grant-deletion-worker.sql`. Reapply `database/grant-runtime.sql` if the API role was created afterward, and run `database/verify-runtime.sql`.
3. Set backend-only `Supabase__AnonKey`, `Supabase__ServiceRoleKey`, and `ConnectionStrings__DeletionWorker`. The worker connection must use the dedicated role, a direct/session endpoint and verified TLS outside disposable local tests. The deletion endpoint returns 503 until all three settings are valid. Never put the service role key in the mobile build.
4. With disposable tenants, verify wrong password, cancellation, concurrent writes, provider outage and retry, duplicate worker execution, active-data removal, revoked/expired sessions, another tenant's survival and a restore that replays tombstones **before** traffic. Inspect logs for passwords and keys. Keep beta no-go until these checks and backup/audit retention periods are approved.
