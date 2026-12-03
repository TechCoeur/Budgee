# Forecast funding context (BG-21 and BG-22)

The `GET /api/v1/plans/current` response is a fresh, read-only calculation. `calculatedAt` is the UTC instant when the API computed it; `asOf` and due dates use the Asia/Manila calendar. It is not an accepted or persisted plan version.

`safeToSpendMinor` uses confirmed available cash only. It protects reservations, the unreserved portions of all unpaid obligations within the selected horizon, buffer and planned savings. A reservation earmarks part of an obligation and does not deduct cash a second time. Unpaid reservations outside the horizon still protect cash. Expected income can improve projected balances but never increases today's safe-to-spend.

`timeline` sorts by local due date, then essential expenses, required debt minimums, discretionary expenses, optional debt repayment, and finally expected income. IDs break ties. Overdue unpaid items are evaluated today. A deficit remains visible even if later income makes the projected balance positive.

`funding` is a suggestion for each unpaid obligation in the horizon. `reservedMinor` and `confirmedMinor` identify portions covered by current cash; `expectedIncome` lists proposed sources and amounts dated before the obligation's due date; `shortfallMinor` is the remainder. The allocation protects essentials and required minimums before optional outflows, then earlier deadlines and IDs. Same-day income is not treated as available before a same-day obligation. None of these fields confirms a payment, reserves funds, initiates a transfer, or guarantees income will arrive.

Funding suggestions are recalculated on each read after financial changes. Draft overrides, accepted versions, and durable snapshots belong to BG-23 and BG-25. Reservation history and richer status transitions belong to BG-24. The Home/Plan journey in BG-26 consumes this context and needs further stale/offline and retry coverage.

## Reservation event history (BG-24 groundwork)

`GET /api/v1/obligations/{id}/reservation-history` returns immutable tenant-scoped audit events for setting, releasing and consuming a reservation. Each event records its active balance; payment consumption records the consumed amount and any released remainder. Reservation changes leave confirmed cash unchanged, while explicit payment confirmation decreases cash once. This endpoint is a history view, not a bank transfer or payment confirmation. Richer obligation status and reversal behavior are still under BG-24 review.

## Unavailable plan display (BG-26 groundwork)

After a successful plan response, the Home/Plan screen remembers only its calculation timestamp. If a later refresh fails, it hides the previous cash figures and shows an unavailable message with that timestamp. The dashboard state is recreated when the signed-in account changes, so the timestamp does not carry between accounts. A retry requests fresh server data; no failed request is displayed as a successful payment.
