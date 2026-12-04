# BG-29–32 release validation record

Status: **no-go** for beta. This is a living evidence record, not a security certification. BG-29 implementation and CI landed in PRs #15 and #16; its Jira closure was accepted with the live provider and backup checks explicitly unverified. The remaining BG-30–32 exit gates below are independent of that closure.

## BG-30–32 acceptance gate (2026-12-04)

| Ticket and scenario | Automated evidence | Remaining acceptance evidence |
|---|---|---|
| BG-30 malicious or unauthorized requests | `SecurityApiTests` covers invalid/expired/ambiguous sessions, foreign identifiers, concurrent writes, tenant facts and private error responses using disposable PostgreSQL in CI. | Run the same JWT, foreign-ID and malformed-input matrix with two disposable Supabase identities against staging; inspect provider role and API configuration. |
| BG-30 private telemetry | `DatabaseFailureRedactsResponseAndFrameworkLogs` asserts no sentinel financial amount or database exception marker in API response and captured logs. | Review actual Render, auth, crash and CI artifacts after sign-in, write and failure; record samples without sensitive content. |
| BG-30 abuse controls | `RateLimitIsPerUserAndRejectedWriteLeavesNoFacts` asserts 429, retry metadata, no mutation and user isolation. | Inspect Supabase Auth abuse settings and run a bounded staging rate test. |
| BG-31 200% large text | Widget coverage checks a shortage, obligation amount and payment navigation at 200% on a phone-sized viewport. | Android and iOS native screenshots and 200% input/recovery screen audits. |
| BG-31 screen reader and wording | Widget copy distinguishes projections, confirmed cash and manual saving; shortage names the obligation. | TalkBack and VoiceOver traversals, order and touch-target/contrast review on both platforms; Figma comparison. |
| BG-32 full journey and recovery | API integration tests exercise financial facts, isolation, idempotency and corrections; Flutter widget tests exercise states. | Connected Android and iOS journey with disposable accounts, restart, dropped response, expired session, restored backup and measured performance. |
| BG-32 release decision | This record identifies no-go gates. | Record release review, owners for failures, approved targets and a go/no-go decision after the checks above. |

Passing CI is evidence for the automated column only. A critical unverified provider or device scenario keeps its ticket open.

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

Keep BG-30–32 open until their missing provider and native evidence is recorded and a human reviews release risks. BG-29 is Done by the user's decision with its unverified live checks retained in Jira; this does not establish beta readiness. No user financial data should be used for testing. Record each failing step, owner and follow-up ticket before a go decision.
