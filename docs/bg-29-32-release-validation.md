# BG-29–32 release validation record

Status: **no-go** for beta. This is a living evidence record, not a security certification.

## Current evidence (2026-12-03, Asia/Manila)

| Check | Result | Evidence and limit |
|---|---|---|
| Render liveness | Pass | `GET https://budgee-des7.onrender.com/health/live` returned 200, `{"status":"ok"}`. |
| Render database readiness | Pass | After applying `FinancialRecordsRelease1` and `BG28SavingsGoals` to staging, `/health/ready` returned 200, `{"status":"ready"}`. This is a connection/security-invariant check, not a backup or full journey test. |
| Anonymous financial access | Pass | Unauthenticated `GET /api/v1/me` returned 401. |
| Account export | Code builds; provider test pending | Draft PR #14 pages tenant-filtered records within a repeatable-read snapshot. Unit test covers >200 records; cross-tenant staging and exported-file inspection await disposable accounts. Export is not deployed on staging. |
| Account deletion | Blocked | No confirmed request, recent reauthentication, durable worker, provider revocation or retention handling yet. BG-29 remains open. |
| Android/iOS beta journeys | Blocked | No recorded connected-device run with two disposable staging accounts, restart and recovery evidence. |

## Threat review and security checks (BG-30)

| Boundary | Risk and required check | Evidence/status |
|---|---|---|
| Supabase Auth to API | Forged/expired/wrong-audience or anonymous JWT; stale session after account deletion | Existing JWT tests and `RegisteredSession`; live matrix with test identities pending. |
| API to PostgreSQL | Foreign IDs, tenant context reuse, privileged role, mutation race and replay | EF tenant filter, FORCE RLS, restricted role audit, idempotency and advisory lock in source; two-tenant staging probes pending. |
| Inputs | Malformed amounts, dates, large payloads, injection and error leakage | Domain validation and 16 KiB body limit in source; malicious-input staging matrix pending. |
| Logs/artifacts | Tokens, raw bodies, debt names and monetary values in Render, crash or test output | API logs operation, status, elapsed time, exception type and request ID; inspect real sign-in/write/failure logs and CI artifacts before sign-off. |
| Device | Secure storage persistence, sign-out, screenshot/clipboard/export leakage | Native inspection pending. Do not put an export on the clipboard by default. |
| Abuse controls | Login and mutation floods, shared IP, user partition bypass | API user limit is 120/minute; controlled staging rate test and Supabase Auth configuration inspection pending. |

## Journey and accessibility traceability (BG-31/32)

| Scenario | Required assertion | Status |
|---|---|---|
| New user on Android and iOS | Sign up, email confirmation, onboarding, wallet, PHP/Asia/Manila | Not run on devices. |
| Primary money flow | Payday, debts/expenses, plan, reserve, partial payment, correction; cash and plan survive restart | Not run on devices. |
| Recovery | Dropped response retries once, expired session, early shortage remains visible | Not run on devices. |
| Export/deletion | Complete owned records, no foreign data; cancel keeps data; recent-auth deletion and job retry | Export code only; deletion absent. |
| 200% text and screen reader | Home/Plan/Goals/More/input/recovery controls, amount/date/obligation/action order; TalkBack and VoiceOver | Source fix for shortage name and narrow timeline amount; device audit pending. |
| Design and copy | Compare Figma intent to native screens; estimates, manual-payment boundary, launch currency/timezone | Source copy reviewed; native screenshot comparison pending. |
| Performance/recovery | Measure agreed latency, backup restore, rollback and privacy-safe beta metrics | Targets and evidence require review; no sign-off. |

## Exit gate

Keep BG-29–32 and the draft PR open until the missing functionality lands, tests pass on disposable staging tenants, Android and iOS runs are recorded, and a human reviews migrations, retention and release risks. No user financial data should be used for testing. Record each failing step, owner and follow-up ticket before a go decision.
