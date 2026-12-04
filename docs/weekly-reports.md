# Weekly reports (BG-35)

Budgee keeps one immutable snapshot per tenant per **local Monday–Sunday week** (Asia/Manila in the MVP).

## Generation

- The BG-33 queue offers a `weekly_report` job every day for the last completed local week. The job's `RunOn` is that week's Monday, and its dedup key is per tenant and week, so it is created once. A missed Monday is picked up the next day.
- `WeeklyReportService.Generate` runs through the idempotent mutation path. If a snapshot for the week already exists, it is returned unchanged and never regenerated. `(UserId, WeekStart)` is unique.
- `POST /api/v1/reports/weekly/latest` lets the user request last week's report immediately. It uses the same code path and returns the scheduled snapshot if one exists.
- `GET /api/v1/reports/weekly` lists history, newest first. `GET /api/v1/reports/weekly/{id}` returns one report. Both are tenant-scoped by RLS.

## What a report contains

**Historical (confirmed facts only):**

| Field | Source |
|---|---|
| Income received | Confirmed income whose `ReceivedOn` falls in the week. Uses the actual amount; legacy rows fall back to the local date of confirmation. |
| Expense payments | Payments on non-debt obligations, by payment `ActualOn` |
| Debt payments, split into principal, interest, fees and not-yet-split | Payments on debt obligations. Payments marked allocation-unknown are kept separate and never guessed. |
| Corrections | Linked reversals, refunds and adjustments, by the local date they were confirmed |
| Net spending | Expense payments + debt payments − corrections |
| Savings | Contributions and contribution corrections, by the local date they were confirmed |

**Correction policy (v1):** a payment counts in the week of its actual date. A correction reduces outflow in the week it was confirmed and is listed with a link to its original payment and whether that payment was in the same week. It is never counted as a separate expense. Summed across weeks, net spending equals ledger payments minus ledger corrections. Debt principal progress is reduced by any principal a correction restores.

**Projection (labelled, from the generation day for 7 days):** expected unconfirmed income, unpaid obligations due, and forecast shortages. It is never added to the historical totals.

**Next steps:** suggestions with counts only. Examples are confirming past-due expected income, reviewing overdue payments, reviewing a shortage, checking upcoming payments, and adding a debt payment split. Nothing is changed automatically.

## Privacy and retention

Reports are RLS tenant rows. The runtime role can only `SELECT`/`INSERT`; snapshots are immutable. Account deletion removes them (`finish_account_deletion`). Report availability notices are in-app only and arrive with BG-34.

## Limits

- Card purchases on credit are not counted as spending until the card due is paid; card payments count as debt payments.
- Reports cover up to 52 past weeks for manual generation; the scheduler only creates the last completed week.
- Projections reflect the day the snapshot was generated and are not refreshed.
