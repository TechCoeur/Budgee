# Can I afford this? (BG-37)

A read-only preview of one purchase against the user's current money plan. It never records a payment, reservation, audit event or cash change, and it is separate from every confirmation endpoint.

## How it works

`GET /api/v1/simulations/affordability?amountMinor=50000&on=2026-12-05` loads the same inputs as `GET /plans/current` inside one repeatable-read transaction (which is rolled back), then runs the pure forecast twice: once as is and once with the purchase added as a temporary optional expense on the chosen date (`Affordability.Simulate` in `Budgee.Domain/Planning`).

- `amountMinor` must be 1 to 1,000,000,000,000 centavos. `on` must fall between today (Asia/Manila) and `horizonEnd` (default today + 30 days, at most 90).
- Same-day ordering matches the forecast: essentials, debt minimums, then the purchase, then expected income.
- The endpoint has its own per-user limit of 30 calls a minute (429 `RATE_LIMITED` with `Retry-After`).

## Result

```json
{
  "result": {
    "status": "Safe | Constrained | AtRisk",
    "safeToSpendBeforeMinor": 700000,
    "safeToSpendAfterMinor": 600000,
    "protectedFundsUsedMinor": 0,
    "affected": [{ "obligationId": "…", "name": "Rent", "kind": "EssentialExpense", "on": "2026-12-08", "deficitMinor": 30000, "addedDeficitMinor": 30000 }],
    "explanation": ["After this purchase, ₱6,000.00 stays safe to spend.", "…"],
    "assumptions": ["This is a preview only. …"]
  },
  "acceptedPlan": "none | accepted | stale",
  "calculatedAt": "2026-12-04T15:00:00Z"
}
```

- **Safe**: the purchase fits inside today's safe-to-spend.
- **Constrained**: no commitment goes short, but the purchase uses protected money (buffer, planned savings, or cash set aside for bills that expected income is projected to cover).
- **AtRisk**: at least one commitment, or the purchase itself, goes short. `affected` lists each one with its date, total deficit and the part caused by this purchase (`addedDeficitMinor`). Later expected income is never counted as money available today.

The check always uses the latest records. `acceptedPlan` is `stale` when the user's accepted plan no longer matches them, and the app asks the user to review the plan.

## App

Home shows a **Can I afford this?** link under Safe to spend. The screen takes an amount and a date within 30 days, and shows the status, safe to spend before and after, anything that would go short, and the assumptions.

## Tests

`backend/Budgee.Tests/AffordabilityTests.cs` covers the three Gherkin scenarios (safe ₱1,000 purchase from ₱7,000; dated bill shortage before payday; repeated simulations leave wallet, obligations, audit events and receipts unchanged), plus invalid amounts and dates, same-day ordering, pre-existing shortages and the rate limit. `mobile/budgee_app/test/affordability_test.dart` covers the screen.
