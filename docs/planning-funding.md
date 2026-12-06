# Forecasts and accepted plans (BG-21–26)

`GET /api/v1/plans/current` is a fresh forecast. `calculatedAt` is UTC; `asOf` and due dates follow the Asia/Manila calendar. The response separates confirmed cash from expected income. `safeToSpendMinor` protects reservations, unpaid obligations in the horizon, buffer, and planned savings. Reservations beyond the horizon remain protected. A reservation is part of its obligation, not a second cash deduction.

The timeline orders essentials, required debt minimums, discretionary expenses, optional debt repayment, then expected income on the same date; IDs break ties. An overdue unpaid item is evaluated today. Deficits remain visible even if later income raises the balance. The `funding` allocation covers each unpaid item from its reservation, confirmed cash, expected paydays before its due date, and a remaining shortfall. These are suggestions; no funds move and no payment is confirmed.

## Plan versions and overrides

* `POST /api/v1/plans/proposals?horizonEnd=YYYY-MM-DD` persists a proposed snapshot with a canonical SHA-256 input hash. The write requires a UUID `Idempotency-Key`.
* `POST /api/v1/plans/accept` with `proposalId` and `inputHash` accepts a proposal only if current financial inputs still match and no newer version has been accepted. Repeating the same idempotency key returns the original result; a different key cannot accept the same proposal twice.
* `GET /api/v1/plans/accepted` returns the latest accepted immutable snapshot, marked `stale` if the forecast inputs changed or its horizon elapsed. `GET /api/v1/plans/history` returns proposed, accepted, and derived superseded statuses with their original snapshots.
* `POST /api/v1/plans/override-preview` takes `acceptedId`, `inputHash`, `obligationId`, `confirmedMinor`, and a reason of 3–300 characters. It returns before/after funding and every affected commitment. Unassigned confirmed cash is used first; optional allocations are moved next, then protected commitments if the user explicitly chooses a risky override. Buffer and planned savings are not treated as free cash.
* `POST /api/v1/plans/override-confirm` takes the same request with a UUID idempotency key. It creates another accepted immutable version after rechecking the active version and live inputs. The reason and before/after snapshots remain in the tenant-scoped append-only audit ledger. The override changes virtual funding only: creditor balance, due date, scheduled amount, reservation, and payment facts stay unchanged.

All write operations run under a per-user serialized database transaction. Preview and confirmation reject stale versions with HTTP 409. An unavailable connection leaves the previous accepted version on the server and the app shows an error and retry action. The mobile Plan tab loads the accepted version on restart and requires explicit review before acceptance or override confirmation.

## Reservations and statuses

`GET /api/v1/obligations/{id}/reservation-history` exposes immutable tenant-scoped set, release, and consumption events. Payment consumes the reserved portion and records any released remainder in the same transaction as the cash deduction. `GET /api/v1/obligations/statuses` derives `scheduled`, `reserved`, `partially_funded`, `paid`, `overdue`, or `cancelled` from current obligations, without rewriting history. Confirming an actual payment is a separate user action. All amounts are integer centavos.

## Payday intervals (BG-55)

`GET /api/v1/plans/paydays?horizonEnd=YYYY-MM-DD` groups obligations by the payday that should cover them. It is read-only: it never confirms income, moves money or marks a payment paid.

* A payday is any non-cancelled income event whose source is marked `isPayday` (the default). Mark side income `isPayday: false` so it counts toward a period without splitting it. For pay on the 10th and 25th, add two monthly income sources.
* Each interval starts on a payday and ends the day before the next payday, so with paydays on the 10th and 25th, the 10th–24th belongs to the 10th and the 25th–9th belongs to the 25th across the month boundary. Monthly paydays anchored on the 29th–31st follow the existing recurrence rule (for example January 31 is followed by February 28).
* The current interval starts on the latest payday on or before today, or is labelled "before your next payday" if there is none. An unpaid overdue obligation is due now and appears in the current interval with `overdue: true`.
* Each interval lists its income with `status` `confirmed`, `expected` or `late` (past-dated and not received). Late income is shown but never counted. `expectedIncomeMinor` and `confirmedIncomeMinor` are reported separately from the wallet's `confirmedAvailableMinor`.
* `totalDueMinor` covers everything due in the interval, including already-paid portions (`paidMinor`). `projectedRemainderMinor` is the interval's confirmed and expected income minus `totalDueMinor`; a negative value is a projected shortage.
* Per-obligation `confirmedFundedMinor`, `expectedFundedMinor` and `shortfallMinor`, and the interval's dated `shortages`, come from the same funding allocation as `/plans/current`, so reservations, confirmed cash and earlier expected income are each used once. Income arriving after a due date never covers it.
* BG-64: `toSetAsideMinor` is everything still unpaid in the interval (`totalDueMinor - paidMinor`), the same amounts `/plans/current` protects, so paying, reversing or rescheduling an item changes it on the next request. `payables` breaks it down by `type` (`bills`, `cards`, `debts`, `loans`, `other`) with `remainingMinor` and `count`; each obligation line also carries its `type`. Card dues are already capped at the card balance before grouping, so nothing is counted twice. Unpaid items from before the current payday are `carriedOver: true` and totalled in `carriedOverMinor`, never merged silently. The PWA shows "To set aside" with the breakdown and "Left to spend after bills" (`projectedRemainderMinor`).
* Editing a source changes only future, unconfirmed events. Confirmed income, payments and accepted plan snapshots are unchanged, and the view is recalculated on every request.
