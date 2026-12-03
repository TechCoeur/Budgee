# Financial records, release 1

This note describes the current expense, debt and payment behavior implemented for BG-17 through BG-20. Amounts in API requests are integer centavos. Due dates and actual payment dates are local calendar dates in Asia/Manila; confirmation timestamps are UTC audit instants.

## Expenses and forecasts

An expense has a category, an essential or discretionary kind, and a fixed or variable classification. A variable amount is an estimate until the user confirms an actual payment. `PUT /api/v1/expenses/{id}/future` changes the selected occurrence and later eligible occurrences in the series. The new amount must still cover each occurrence's paid amount and reservation. `POST /api/v1/expenses/{id}/cancel-future` cancels only unpaid, unreserved future occurrences. Existing paid facts remain in history. Cancelled occurrences are excluded from forecasts.

`POST /api/v1/obligations/{id}/pay` normally caps a payment at the remaining planned amount and confirmed cash. A partial payment leaves the remaining plan open. To mark an expense's final actual amount, the caller sets `reportedActual: true` and provides a reason. The server preserves the original estimate in `originalEstimateMinor`, records the full actual outflow, and closes that expense occurrence at the actual total. This path can record an outflow above confirmed cash; confirmed cash then becomes negative. Negative cash is an explicit deficit; safe to spend remains zero. The app must not present it as available money. The original plan versus actual variance is exposed as `actualVarianceMinor` on the obligation. This is a ledger policy for a reported transaction, not permission to initiate an overdraft.

## Debts and allocations

`POST /api/v1/debts` accepts `type`, nullable `annualRateBps`, `dueOn`, and `frequency`. A null rate means unknown; no interest is inferred. Scheduled minimums are materialized through the next year. `PUT /api/v1/debts/{id}/future` updates the debt terms and replaces unpaid, unreserved upcoming events. Paid occurrences remain unchanged. A reservation must be released before the relevant schedule can change.

Debt payment confirmation requires either `allocationUnknown: true` or an explicit principal, interest and fees split that sums to the amount. Only the principal component reduces the recorded principal balance. An unknown split leaves that balance unchanged. `POST /api/v1/debts/{id}/extra-payment` records an additional repayment only when the amount fits the current safe to spend after planned commitments in the supported 90-day forecast.

`GET /api/v1/debts/{id}/extra-payment-guidance` shows the optional amount available after protected commitments over that same 90-day horizon. It recommends zero if the forecast has a shortage. This is a cash safety bound, not a creditor payoff or interest optimization guarantee.

When a creditor statement differs from the recorded principal balance, `POST /api/v1/debts/{id}/balance-correction` sets the stated balance with a reason. An immutable event preserves the prior and new balances; `GET /api/v1/debt-balance-corrections` exposes that history. This is a statement correction, not inferred interest accrual.

## Corrections

Payments and correction events are append-only. `POST /api/v1/payments/{id}/reverse` reverses an untouched payment in full. `POST /api/v1/payments/{id}/correct` records a `Refund` or `Adjustment` event for a partial amount. Multiple corrections can never total more than the original payment. For a debt payment with known allocation, the caller must state the principal restored; for unknown allocation, it remains unknown. Corrections credit cash, reduce the confirmed paid total and restore only stated principal. The original confirmation and its timestamp remain available from `GET /api/v1/payments`; linked events are available from `GET /api/v1/payment-corrections`.

All writes use an idempotency key, a user-scoped transaction lock, tenant ownership checks and database row-level security. The `FinancialRecordsRelease1` migration adds the fields and correction tables, backfills existing payment dates and debt schedule dates, and applies tenant policies. Its downgrade is deliberately disabled because it would discard immutable financial history. The upgrade is tested against a database containing preexisting debt and payment records. Migration application to a non-test environment and any release remain subject to review.
