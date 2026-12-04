# Debt payoff strategies (BG-36)

Read-only guidance for optional extra repayments. It suggests an order and a safe amount, and shows payoff estimates only when the terms are known. It never records a payment, contacts a creditor or changes a repayment arrangement.

## Endpoint

`GET /api/v1/debts/strategy?strategy=Snowball|Avalanche&monthlyExtraMinor=N` (defaults: `Snowball`, `0`). Runs in a repeatable-read transaction that is rolled back.

## Rules (`DebtStrategy` in `Budgee.Domain/Planning`)

- **Order.** Only debts with a recorded balance above zero.
  - Snowball: smallest balance first; ties go to the higher known rate, then name, then id.
  - Avalanche: highest known yearly rate first; unknown rates come last; ties go to the smaller balance, then name, then id.
- **Safe extra now.** Uses the same 90-day forecast as `/debts/{id}/extra-payment-guidance`. If any bill or debt minimum in that window is short, the suggestion is 0. Otherwise it is today's safe-to-spend (already net of reservations, essentials, minimums, other planned outflows, buffer and planned savings), capped at the first debt's balance.
- **Payoff estimate.** Only when every open debt has a known rate and a recurring, non-zero minimum. Otherwise each debt lists what is missing (`Interest rate is unknown.`, `Repayment schedule is one-off…`, `Minimum payment is zero.`) and no dates are shown.
  - Monthly steps: interest = balance × yearly rate ÷ 12, rounded half away from zero to the centavo; each open debt gets its minimum; `monthlyExtraMinor` plus any minimum freed by a paid-off debt goes to the next debt in order.
  - Weekly, every-two-weeks and twice-monthly minimums are averaged per month (×52/12, ×26/12, ×2).
  - A debt that is not cleared within 50 years is flagged (the minimum may not cover interest) and the plan gives no debt-free date.
  - Fees, penalties, variable rates and promotional terms are not modelled; this is disclosed in `assumptions`.

## App

Finance → **Debt payoff plan**: Snowball/Avalanche toggle, an optional monthly extra for the estimate, the safe extra now and its target, estimated debt-free month and interest (or a "needs more details" notice), the ordered list with missing terms, and the assumptions.

## Tests

`backend/Budgee.Tests/DebtStrategyTests.cs`: strategy order (Gherkin 1), shortage suppresses extras (Gherkin 2), unknown rate or one-off schedule blocks dates (Gherkin 3), equal ties, zero APR, an independent amortization fixture (₱10,000 at 12% with ₱2,000/month: 6 months, ₱311.17 interest), rollover of freed minimums, avalanche never costing more interest than snowball, minimum below interest, frequency conversion, reproducibility, and API tests proving the endpoint writes nothing. `mobile/budgee_app/test/debt_strategy_test.dart` covers the screen.

Not included: saving a preferred strategy or a custom order (no migration in this ticket), and automatic repayment.
