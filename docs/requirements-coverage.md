# Requirements and design review

Reviewed supplied BRD v1.0, technical specification v1.0, Figma export, generator v2.2 and page-flow reference on October 10, 2026. Original references are copied unchanged under `docs/reference` and `docs/design`. Original files outside this repository remain intact.

## Reconciliation

The technical specification proposed NestJS/Fastify; the approved Flutter + C#/.NET 10 + Supabase + Render stack supersedes it. Its integer-minor-unit rules, immutable confirmations, idempotency, deterministic forecasts and tenant isolation remain applicable. Online-first writes are explicitly allowed by the specification and adopted for the foundation.

Figma provides 14 designed states, Home / Plan / Goals / More navigation, Budgee logos, Nunito, teal #28584F, sage #83B9A0, mint #B8DDC1, coral #F49A82, ivory #FFFCF6, charcoal #263B38 and restrained red #D64545. This implementation follows those tokens and hierarchy, with responsive Flutter layout rather than fixed 390×844 coordinates.

The prototype uses sample USD amounts and a monthly residual balance, whereas the BRD requires confirmed-cash safe-to-spend with date-aware shortages. PHP fixtures and separate confirmed/projected amounts resolve this discrepancy. Prototype forms navigate without persistence; implemented forms call the API. Authentication, opening cash, shortage, confirmation and reservation states are necessary additions. Reports, reminders and achievements remain deferred by the BRD's release sequencing; savings goals are implemented in BG-28.

## Coverage of the first slice

| Requirements | Current implementation | Remaining work |
|---|---|---|
| BR-001–005 | Multiple income schedules, recurrence expansion, expected/confirmed distinction, actual receipt amount/date, future event/source editing and cancellation, idempotent horizon extension, irregular dated events | Legacy receipt dates remain unknown where they were never captured; mobile does not yet expose source-level editing or horizon maintenance |
| BR-006–009 | Debt balance and type, nullable APR, recurring minimum schedule, explicit or unknown payment allocation, balance corrections and protected additional repayments | Creditor statement import and automatic interest accrual |
| BR-010–011 | Due-date timeline, deterministic order, payday funding and versioned allocation override previews | Provider/device review |
| BR-014–018 | Essential/discretionary and fixed/variable expense metadata, editable future estimates, series cancellation and partial confirmations | Richer merchant/category management |
| BR-019 | Reported actual expense outflow can exceed its estimate, with original estimate, variance and negative-cash shortage preserved | Guided recovery plan |
| BR-020,023,025–028 | Date-aware forecast, shortage warnings, reservation lifecycle, accepted snapshots, safe-to-spend and refresh | Provider/device review |
| BR-021–024 | Due-date forecast, per-obligation funding and previewed adjustments | Provider/device review |
| BR-029–033 | Protected savings guidance, tenant-owned goals, explicit contribution/correction ledger, progress and suspendable allocations | Provider/device review |
| BR-034–043 | BG-33 idempotent scheduled jobs with leases, retries, dead letters and daily recurrence extension ([scheduled jobs](scheduled-jobs.md)); BG-35 timezone-aware weekly report snapshots ([weekly reports](weekly-reports.md)); BG-34 privacy-safe in-app reminders ([reminders](reminders.md)) | Safe motivational achievements; FCM push, device tokens and quiet hours wait for native apps |
| Security/privacy | Supabase JWT, secure mobile session, tenant filters, FORCE RLS, atomic receipts/audits | [BG-10](bg-10-validation.md) implements PKCE recovery, session rejection and account isolation. Live iOS email recovery/sign-in, sign-out/restart, a second account and unsaved-draft restart passed; Android emulator secure-storage persistence/isolation passed. Real provider expiry/revocation, unchanged financial snapshots, cold recovery and safe expired-link rejection also passed on iOS. Android sign-in, signed-in/signed-out restart, cold recovery/recovery restart, password update and account-switch checks also passed by operator observation. Android live revoked-session expiry also returned to sign-in and discarded the draft; expired-email rejection passed. Physical-device/release checks (BG-13), export/deletion, retention and human review remain. Scoped real-provider API checks passed in BG-9/BG-11 |

## Foundation validation ticket

This release 1 ticket validates and documents the existing monorepo against technical specification §§3, 11 and 13; it does not implement the remaining product flows in the table above. The supplied Gherkin requires a reproducible checkout of the foundation branch and preservation of the original references, with superseded stack choices explained separately. The exact scenarios, clean-checkout evidence and unchanged reference hashes are recorded in [validation](validation.md#gherkin-acceptance-criteria). No child-ticket prerequisite applies.

| Foundation scope | Evidence | Limit |
|---|---|---|
| Preserve and validate existing Flutter/.NET modules | Locked restores, Release build, existing financial domain/API tests, Flutter format/analyze/tests; [native debug builds](native-toolchain-validation.md) now pass locally | Native device/provider behavior, release signing and remote CI remain unverified |
| Reproduce setup from source | `scripts/validate-foundation.sh`, SDK/PATH prerequisites, commands aligned with CI | Working source is on the foundation branch; see the branch baseline in [validation](validation.md) |
| Verify database setup without changing user data | Actual PostgreSQL 17 migrations, model drift check, generated SQL applied twice, financial records/receipts preserved on migration reapplication | No live Supabase migration/backup/restore has been performed |
| Verify API foundation | Configuration rejects missing/insecure origins, anonymous live/ready checks, no-store/request-ID headers, session-derived owner/PHP/Asia/Manila | Real Supabase JWKS/session refresh remains unverified |
| Verify mobile startup foundation | Unconfigured branded state and configured signed-out login gate without wallet access | Widget/provider tests do not verify platform Keychain/Keystore |
| Verify deployable image | Build plus restricted-role container smoke, ready 503 before migrations then 200, unauthenticated API 401, non-root UID | No Render staging deployment or remote CI result is claimed |

No schema, financial API payload, calculation, session ownership rule or release scope changed. Actual commands, results and remaining blockers are recorded in [validation](validation.md).

## Next implementation sequence

BG-11 is Done. [BG-11 validation](bg-11-validation.md) and the archived live report record the final security evidence, including 13 passing live checks and merged PR #3. BG-10 now adds mobile password recovery, secure PKCE verification, rejected-session handling and account-switch isolation. [BG-10 validation](bg-10-validation.md) separates automated/local native evidence from outstanding real-provider and Android-device criteria; BG-10 and BG-13 remain open.

1. BG-9 development environment checks are complete in Staging-Budgee: approved private-schema migrations, restricted-role/FORCE RLS audit, verified session-pooler TLS, API readiness, configured Android secret separation and real ES256/JWKS sessions with cross-user read/write denial all pass. Test users had confirmed email status; email delivery and device/session-refresh behavior remain later-ticket checks. See [BG-9 evidence](bg-9-validation.md).
2. Run on Android/iOS with secure-storage configuration. Finish password reset/account recovery and opening-balance corrections. Review and stage the BG-17–20 expense, debt and payment changes.
3. Add payday funding allocations and user priority overrides, with shortage explanations.
4. Add versioned accepted plans and reproducible snapshots, savings goals and progress. Finish export, deletion and retention before a public beta.
5. Deploy to Render staging, test TLS/health/rollback/backups, and only then add recurring workers, FCM and reports.

## Preview limits

Compatibility API lists and forecast inputs fail visibly above 5,000 records rather than silently truncating calculations. New record-page routes use stable tenant-scoped UUID cursors (page size 1–200); a quiescent full walk returns each row once. Forecast horizon is 30 days by default, maximum 90. Idempotency receipts are retained indefinitely pending an owner-reviewed archive design. A 30-day conservative reserve is an explicit assumption, not a guarantee that every future obligation is funded.
