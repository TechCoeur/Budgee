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
