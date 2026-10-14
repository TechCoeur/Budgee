# BG-11 — API, tenant and mutation security validation

Validated October 14, 2026 (Asia/Manila). Ticket: [BG-11](https://techcoeur.atlassian.net/browse/BG-11). The implementation and startup regression fix are merged in PR #2. All 13 final-code live checks passed on revision `1446c6d`, including real provider rotation and genuine expiry; [the archived report](evidence/bg-11-live-validation-2026-10-14.json) records the full result. BG-11's implementation and security acceptance evidence are complete. Hosted deployment approval remains a separate release step. Earlier preparation results below retain their original scope and chronology.

## Changes

- Require exactly one valid user UUID, session UUID, authenticated role and boolean `is_anonymous=false` after asymmetric signature/issuer/audience/lifetime validation. Reject absent, malformed and duplicate identity claims. Reject credentials/fragments embedded in the configured provider origin.
- Audit the actual runtime database role on every connection checkout, before tenant data access: no elevated attributes, memberships or ownership; only reviewed table/column privileges; private owner-only migration history; FORCE RLS and exactly the reviewed tenant read/write policy on all seven tables. Readiness fails with 503 and financial requests with sanitized 500 when the audit fails. The owner-only read audit is aligned with runtime checks. No new schema migration or automatic privilege repair is introduced.
- Enforce ownership and immutable-payment/audit/receipt rules through synchronous and asynchronous EF save overloads. Reject mutation transactions without a user before taking locks or reading receipts.
- Preserve the existing per-user advisory transaction lock and atomic cash/payment/audit/receipt commit. Return a stable `RATE_LIMITED` error and `Retry-After` for the existing per-user, per-instance quota.
- Suppress EF, Npgsql and bearer diagnostics even under verbose category configuration. Preserve safe exception-type/request-ID logging and generic failure responses.

## Executed checks

| Check | Actual result |
|---|---|
| Original baseline backend tests | PASS: 56 passed, 0 failed, 0 skipped |
| `bash scripts/validate-foundation.sh backend` after final implementation | PASS: locked restore; Release build, 0 warnings/errors; **95 tests passed**, 0 failed, 0 skipped; no pending EF model changes; idempotent migration SQL generated |
| `docker build -f deploy/Dockerfile -t budgee-api:bg11 .` | PASS: Release API image built; local image digest `sha256:f8a3276d903202293a03743834e45d62e1a366e2d0ce7b005589bcf0c9739fcf` |
| `bash scripts/smoke-container.sh budgee-api:bg11` | PASS: live 200; ready 503 before migrations; anonymous financial API 401; runtime UID 1654; reviewed migration artifact applied twice; ready 200 after each application |
| Reference/design preservation | PASS: no changes under `docs/reference` or `docs/design` relative to BG-9 baseline |

The final backend test run took 8 seconds and added 39 cases to the 56-case baseline. Reports are under ignored `artifacts/test-results/foundation.trx` and `bg-11-baseline.trx`; disposable container apply logs are `artifacts/migration-first-apply.log` and `migration-repeat-apply.log`. The reviewed migration artifact hash was `01561713b008e8813c13c45f349201d561090f48313227fac3287c2a34ce6358`. This differs from BG-9 because the read-only privilege audit was strengthened; original EF migrations and schema are unchanged.

All database tests use disposable PostgreSQL 17 and synthetic financial data. API tests use restricted `budgee_api` credentials and the real JWT bearer handler with ephemeral RSA/EC keys. No provider financial data, private signing keys or live passwords were accessed. Flutter/device checks were not rerun: this ticket changes only backend security, tests, read-only database audit and documentation.

## Acceptance and security matrix

| Requirement/scenario | Result | Evidence and assertions |
|---|---|---|
| A submits B's obligation ID | PASS, automated | `SecurityApiTests.EveryReadAndIdentifierWritePreservesTenantIsolation`: both debt and expense obligation payment/reservation routes return 404; foreign income confirmation returns 404; both tenants' cash, income, debt, obligations and payments remain unchanged; rejected requests add no audit/receipt. All list routes and forecast exclude foreign data. Creation payload ownership hints do not override the session. |
| Concurrent identical payment key/input | PASS, automated | `ApiTests.ConcurrentRetriesRecordExactlyOnePaymentAndAudit`: identical result IDs, cash decreases once, one payment, one payment audit and one additional receipt; reservation and forecast outputs remain correct. |
| Reuse key for different amount/route | PASS, automated | Existing retry test plus `SecurityApiTests.ConcurrentMismatchedKeysAndDifferentPaymentsCannotDoubleSpend`: one winner and one conflict for concurrent different amounts; reservation route reuse returns `IDEMPOTENCY_CONFLICT`; no additional facts/change. Distinct keys competing for insufficient cash cannot double-spend. |
| Same key across different tenants | PASS, automated | `SecurityApiTests.SameKeyIsScopedToItsUser`: each user gets its own wallet/audit/receipt with independent cash. |
| All API read/write authentication boundaries | PASS, automated | `EveryFinancialEndpointRequiresAuthentication` exercises all 13 financial method/routes. Existing tests reject wrong issuer, audience, role, signature, expiry, anonymous and legacy HS256; ES256/RS256 valid sessions pass. New signed-token cases reject missing expiry, future validity, malformed/empty/missing UUIDs, missing or string-typed anonymity, service role and duplicate identity claims. |
| JWKS caching and rotation overlap | PASS, automated | `JwksRotationTests.ProductionRetrieverCachesAndRefreshesOverlappingKeysThroughBearerHandler`: production retriever/ConfigurationManager caches public JWKS; unknown new kid refreshes overlapping keys and becomes accepted; old key remains accepted during overlap; expired/tampered signatures return 401. Only the JWKS document transport is in memory. |
| Direct restricted-role SQL isolation | PASS, automated | `SecurityDatabaseTests.ReusedSingleConnectionAndConcurrentUsersCannotReadOrWriteAnotherTenant`: all seven tables hide foreign rows, cross-user INSERT fails 42501, cross-user wallet UPDATE affects zero rows; EF query filters are bypassed in test reads to prove RLS is independently effective. Existing composite foreign-key test prevents cross-tenant payment linkage. |
| Pooled/concurrent tenant isolation | PASS, automated | Same physical PostgreSQL backend PID reused with pool size 1 for A → anonymous → B → A → anonymous → B; context is always reset to the authenticated tenant and anonymous reads expose nothing. Twelve concurrent user contexts share that pool and retain their own cash/ownership. API concurrent writes separately exercise advisory locking. |
| Append-only facts and all save paths | PASS, automated | `ImmutableFactsDenyDirectUpdatesDeletesAndTruncation`: payment/audit/receipt UPDATE, DELETE, TRUNCATE fail 42501 and records survive. `EverySaveOverloadEnforcesOwnershipAndImmutability`: synchronous/asynchronous saves reject foreign ownership and immutable fact modification/deletion; EF's composite key also blocks tenant reassignment. |
| Runtime privilege/policy drift | PASS, automated | Runtime/readiness and owner audit reject BYPASSRLS, superuser, role membership, payment table UPDATE, payment column UPDATE, missing FORCE RLS, an additional permissive policy and a weakened existing policy. Tests restore each injected change and confirm readiness recovers. Sync/async connection paths are checked. |
| Atomic rollback | PASS, automated | Existing `DatabaseFailureRollsBackCashPaymentAuditAndReceiptTogether` persists cash inside a transaction before injecting a later CHECK failure. Cash/obligation/payment/audit/receipt all roll back; the same key subsequently succeeds. Insufficient-cash debt failure also preserves debt and allows a later legitimate retry. |
| Configuration/transport | PASS, automated | Existing connection-policy/provisioning tests reject owner/service roles, transaction port 6543, unverified remote TLS, multiplexing, reset-disabled pooling and invalid credentials. New startup tests reject provider URL userinfo/fragment. Real certificate/hostname behavior needs the provider check below. |
| Response/log redaction | PASS, automated | `DatabaseFailureRedactsResponseAndFrameworkLogs` injects a unique SQL exception marker under intentionally verbose EF/Npgsql/bearer settings. The response contains only `SERVER_ERROR` and matching request ID; SQL, private marker, stack/provider details and financial input are absent from response and captured logs. A sanitized request-failure log is present. Invalid-token challenges omit diagnostic error descriptions. |
| Per-user quota | PASS, automated | `RateLimitIsPerUserAndRejectedWriteLeavesNoFacts`: after 120 financial requests, next write is 429 with stable code/request ID/Retry-After; no new audit/receipt; another user's quota and health endpoints remain usable. |
| Final code against real Supabase sessions/TLS/session pooler | PASS, live | Final revision `1446c6d`, two real ES256 sessions, restricted runtime role, all API read/write boundaries, seven-table SQL isolation with six tenant switches on one backend, concurrent payment counts/rollback, quota and preserved pre-existing records; archived report linked above. |
| Real provider signing-key rotation and access-token expiry | PASS, live | Operator performed rotation; new key accepted in 1.69 seconds, old token accepted during overlap, original unmodified expired token returned 401 and refreshed genuine session returned 200. Live verbose-log/redaction check passed. Hosted logging/latency remains release-environment verification, outside this local API/provider drill. |

## Provider closeout and release boundary

The [single live closeout runner](bg-11-live-closeout.md) completed the previously outstanding provider/session/TLS/SQL/concurrency/rotation/expiry/logging checks. The user merged the implementation/startup fix and performed the protected provider actions. No critical BG-11 acceptance check remains blocked by missing live evidence.

Before a hosted release, verify ingress, hosted logging configuration and per-checkout audit latency in the actual deployment, and review any provider-version/policy differences. The live drill used a local final-code API with the real Supabase session pooler; it does not establish Render deployment health or immediate detection of provider logout/key revocation. Credentials stayed in process memory and existing records were preserved; new synthetic immutable test facts remain. No migration, owner-credential use or key revocation was performed by the runner.

Primary behavior references: [Supabase JWT claims](https://supabase.com/docs/guides/auth/jwt-fields), [ASP.NET Core bearer validation](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0), [Npgsql TLS](https://www.npgsql.org/doc/security.html). Product contracts: [API](api.md), [architecture](architecture.md), [deployment](deployment.md).

## CI startup-test follow-up after merge

[PR #1](https://github.com/TechCoeur/Budgee/pull/1) merged BG-11 into `feat/bg-9-supabase-development` as `84c0b93`. A supplied GitHub Actions failure showed 94/95 tests passing: the Production unsafe-TLS startup case expected `OptionsValidationException` but received `ObjectDisposedException` for `IServiceProvider` from `DeferredHost.StartAsync`.

Framework source explains the race: [Host.StartAsync](https://github.com/dotnet/runtime/blob/v10.0.12/src/libraries/Microsoft.Extensions.Hosting/src/Internal/Host.cs) logs and throws the original validation error; [RunAsync](https://github.com/dotnet/runtime/blob/v10.0.12/src/libraries/Microsoft.Extensions.Hosting.Abstractions/src/HostingAbstractionsHostExtensions.cs) then disposes the failed host; [DeferredHost.StartAsync](https://github.com/dotnet/aspnetcore/blob/v10.0.12/src/Mvc/Mvc.Testing/src/DeferredHostBuilder.cs) may attempt to resolve the host lifetime after that disposal. Natural targeted baseline runs passed locally, so no deterministic baseline failure is claimed.

`feat/fix-bg-11-ci-startup-validation` adds a test-only factory that captures the actual host-logged `OptionsValidationException`. If the harness subsequently encounters disposal of `IServiceProvider`, it rethrows that original validation error with its stack preserved. Disposal without a captured validation failure is never accepted. Existing assertions still require the exact validation type, the correct configuration message and no secret marker. Production application code, TLS restrictions and financial/database behavior are unchanged.

Two regression cases explicitly wait for invalid application startup and host disposal before attempting the deferred start, forcing the reported ordering for provider-origin and database-TLS validation. A positive case verifies that valid configuration still starts normally.

Executed October 14, 2026:

- Targeted startup/configuration suite: **10/10 passed** (`artifacts/test-results/ci-startup-fix.trx`).
- Full local backend validation: **98/98 passed**, no build warnings/errors, no pending EF model changes (`artifacts/test-results/foundation.trx`).
- Full backend Release build and tests inside official `mcr.microsoft.com/dotnet/sdk:10.0` Linux ARM64 container with disposable PostgreSQL through Docker: **98/98 passed**, no build warnings/errors (`artifacts/ci-linux/ci-linux.trx`). This is local Linux evidence; it is not a GitHub-hosted Ubuntu/x64 result.

The startup fix is merged into `main` in [PR #2](https://github.com/TechCoeur/Budgee/pull/2), commit `6eb627f`. [The merge CI run](https://github.com/TechCoeur/Budgee/actions/runs/38522664751) passed both backend and mobile jobs. Live-provider checks subsequently passed as recorded below.

## Live closeout workflow prepared October 14

The merged-code runtime report confirms actual restricted-role/TLS authentication, incorrect-password rejection, live/ready=200 and unauthenticated API=401 at local port 5081. The subsequent BG-9 session helper refused an existing wallet before writing fixtures; no successful BG-11 session report was produced by that attempt.

Use the [single live closeout runner](bg-11-live-closeout.md), `python3 scripts/validate-bg11.py`, for the remaining work. It accepts existing disposable test-user wallets, preserves their prior records, and performs financial/SQL/TLS/quota/logging checks before operator-assisted real signing-key rotation and genuine expiry. It saves one credential-free report and never changes signing credentials automatically or marks a partial run complete.

Runner preparation checks passed: 11 Python helper unit tests; full backend suite 99/99 on macOS; full Release build and 99/99 backend tests plus 11 helper tests in a Linux ARM64 .NET SDK container. The new real-API/disposable-PostgreSQL integration case runs this exact helper's financial, restricted SQL and quota checks with two pre-existing wallets. No new schema or production API behavior changed. **These are automated preparation results, not a claim that the full live closeout has passed.**

The first full runner attempt passed database TLS/negative probes and final-code API readiness, then stopped at provider sign-in because the host's Python.org installation had no HTTPS CA bundle. The runner now uses verified system curl for Supabase HTTPS and checks public signing-key discovery before passwords are entered. Fourteen helper tests cover exact private body/header round trips over real local TLS, rejection of mismatched hostnames and untrusted certificates, process-argument privacy, preflight failure and sanitized errors. Public Staging-Budgee JWKS discovery passed on the affected Mac without credentials after this fix. This transport correction does not itself satisfy the remaining live-session stages.

## Final live result — PASS

The operator's full run started October 14 at 16:18:59 Asia/Manila and finished at 17:21:00. All **13/13 stages passed** on revision `1446c6dac87c9c54d70486c9fb64162f362741b3`; the API DLL SHA-256 is `a8ae310ef07575731bfa7d5547485de9410cd24a40c6e96e18d675a765fa1ceb`. The [archived JSON evidence](evidence/bg-11-live-validation-2026-10-14.json) contains no credentials, account emails, financial snapshots or raw logs. Both users' prior wallet/list records survived unchanged and synthetic transactions returned confirmed cash to its baseline.

The corrected HTTPS helper also passed all 14 Python tests and the real-API/restricted-PostgreSQL runner regression. This complements the earlier full 99-test backend runs; no full-suite rerun is claimed for the HTTPS-only correction.
