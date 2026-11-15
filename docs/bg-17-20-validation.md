# BG-17–20 release review

Reviewed against the four Jira requirements and their Gherkin scenarios on 2026-11-15, based on `origin/main` at `adabb37`. This is local and disposable-database evidence; no staging or production financial data was changed.

| Ticket | Acceptance evidence | Result |
|---|---|---|
| BG-17 | Variable estimate is a projected dated obligation; changing future occurrences preserves paid history; partial actual payment updates cash, remaining amount and forecast | Pass: API and Flutter widget tests |
| BG-18 | Monthly debt schedule materializes once; future terms preserve paid events; nullable APR is shown as unknown without inferred interest | Pass: API and Flutter widget tests |
| BG-19 | Principal-only balance reduction, explicit or unknown allocation, balance-correction history, and protected extra-payment cap | Pass for recorded payments; an explicit optional repayment recommendation has not been implemented or tested |
| BG-20 | Over-plan actual and negative-cash policy, variance, payment date, linked corrections and idempotent reversal | Pass: API tests; Flutter correction access test |

Checks: 121 .NET tests passed against disposable PostgreSQL, including tenant isolation and migration upgrade from the prior schema; 36 Flutter tests and Flutter analysis passed. Android release APK and iOS simulator builds passed. EF model drift check found no changes after the new migration. The Android release build exposed a stale tracked generated registrant; removing it made the release build pass.

The migration preserves old debt and payment records, backfills unknown historical dates conservatively, creates correction tables with tenant row-level security and restricted runtime grants, and is intentionally not reversible because downgrade would discard financial history. It has not been applied to a shared environment. A human reviewer must approve its scope and the environment action before release. BG-19 also needs a visible optional repayment recommendation, computed with the same protected 90-day horizon as the payment cap, before its acceptance criteria can be closed.
