# Debt payments, receipts and progress (BG-56)

Record a payment from inside a specific debt or loan, keep its evidence, and review progress for a period. Everything is integer centavos; dates use the Asia/Manila calendar and audit instants are UTC.

## Recording a payment

`POST /api/v1/debts/{id}/payments` with a UUID `Idempotency-Key`:

```json
{
  "amountMinor": 100000,
  "actualOn": "2026-12-04",
  "obligationId": null,
  "principalMinor": 80000, "interestMinor": 20000, "feesMinor": 0,
  "allocationUnknown": false,
  "reference": "OR-12345",
  "receipt": { "fileName": "receipt.png", "contentType": "image/png", "data": "<base64>" }
}
```

* `actualOn` defaults to today and must be within the past year, never in the future.
* `obligationId` links the payment to one of this debt's unpaid scheduled payments (partial payments are allowed, up to what is left). Leave it out for an additional payment; Budgee creates a one-off additional obligation for it. A recorded additional payment is a fact, so unlike the forward-looking `/debts/{id}/extra-payment` it is not limited by projected safe-to-spend. It still cannot exceed confirmed available cash or the recorded balance.
* Give the creditor's split (principal + interest + fees must equal the amount), or set `allocationUnknown: true` with no split. Only confirmed principal reduces the verified balance. An unknown split is shown in history with `principalImpact: "unknown"` and is never counted as a principal reduction. When the creditor statement arrives, reconcile it with the existing audited `POST /debts/{id}/balance-correction`.
* `reference` is optional (up to 100 characters). `receipt` is optional: one JPEG or PNG up to 2 MB whose bytes match the declared type. An invalid receipt rejects the whole request, so nothing is recorded.
* Cash, the scheduled payment, any reservation, the debt balance, the payment, its receipt and the audit events are written in one transaction. Retrying with the same key returns the original result without repeating any effect; reusing a key with different input returns 409. The same reference number can be used on two separate payments, since only the idempotency key identifies a retry.

Writes to this endpoint and to `POST /cards/{id}/entries` may be up to 3 MB so they can carry one image. Every other request keeps the 16 KB body limit.

## History, receipts and corrections

`GET /api/v1/debts/{id}/payments` lists the debt's payments, newest first, with their split, `principalImpact`, reference, `hasReceipt`, the scheduled payment they were applied to, and linked corrections (`status`: `confirmed`, `corrected` or `reversed`, plus `netAmountMinor`). Receipt bytes are only returned by `GET /api/v1/payments/{id}/receipt`, with `Cache-Control: no-store`.

Payments are immutable. Use the existing `POST /payments/{id}/reverse` or `/correct`; the original payment, its reference and receipt stay in history with the linked correction. Reversing or refunding an additional payment shrinks its one-off obligation to what is still paid, or cancels it when nothing is left, so no new bill appears in the plan.

For a credit card's linked debt, an additional payment lowers the card balance without touching individual statement dues. Planning (Plan, By payday, affordability, savings checks) caps the card's unpaid dues, earliest first, at the card's recorded balance, so that payment is not protected twice. Stored dues are unchanged, so a reversal restores them.

Receipts are stored in `budgee.payment_receipts` under the same tenant row-level security as other financial records. Another user gets 404 for the debt, its history, its report and the receipt, without any reference or image bytes. Receipts are included in the account export and removed with the account's payments on deletion.

## Period report

`GET /api/v1/debts/{id}/report?from=YYYY-MM-DD&to=YYYY-MM-DD` (default: first of this month to today; up to one year) returns:

* `totalPaidMinor`, `knownPrincipalMinor`, `interestMinor`, `feesMinor`, and `unknownAllocationMinor` for payments dated in the period.
* `correctionsMinor` and `restoredPrincipalMinor` for corrections confirmed in the period, and the resulting `netPaidMinor` and `netKnownPrincipalReductionMinor`.
* `balanceAdjustmentMinor` from audited balance corrections in the period.
* `remainingVerifiedPrincipalMinor`: today's recorded balance (`remainingAsOf`).
* `dueMinor`, `paidTowardDueMinor` and each scheduled payment due in the period with its status.
* `events`: every payment, correction and balance adjustment in the period for drill-down.
* `uncertainties`: plain-language notes, for example when part of the period's payments have an unknown split.

The report is deterministic and uses no AI. Optional AI commentary is a separate follow-up.

## App

Finance → Debts & loans → a debt opens its detail screen: verified balance, period progress (this month, last month, last 90 days), payment history with receipt viewing and reversal, and **Record payment**. Editing the debt's terms moved to the edit button on that screen.
