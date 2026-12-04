# Card spending guardrails (BG-40)

Budgee's card figures use manual entries and a personal spending cap. They do not read bank notifications, SMS, email, or transaction feeds. Automatic bank-origin ingestion is reserved for a future paid upgrade. A cap is advisory and cannot stop a bank transaction.

This release targets the responsive PWA/web experience on desktop and mobile browsers. Android and iOS native installation, permissions and physical-device validation are deferred; browser push is also outside this release's acceptance gate.

## Records and reconciliation

- Credit cards link to an existing `CreditCard` debt. Purchases and refunds change its recorded balance, but do not alter wallet cash. A confirmed payment must first be made in the existing debt obligation flow; an optional `CreditPayment` card entry links that payment for display and does not change cash or debt a second time. Outstanding debt includes any external debt balance corrections.
- Each credit purchase also schedules card dues on the linked debt (`Credit card` category, one series per purchase). A one-time purchase is due on the first due day after its statement cutoff. An installment purchase is split into monthly dues starting on that date; expected interest (total pesos, or a monthly add-on rate on the original purchase, e.g. 1% a month on ₱12,000 over 12 months adds ₱1,440) is added and any centavo remainder goes on the first due. Dues already past on entry are not scheduled. A refund reduces that purchase's unpaid dues (latest first); correcting the refund restores them; correcting the purchase cancels its dues and is refused once one of its dues has a confirmed payment. Editing the debt's own minimum schedule leaves card dues unchanged.
- `GET /api/v1/card-entries` lists all card activity for the payment history's "Card spending" section.
- Debit cards share Budgee's single confirmed wallet. A manual debit purchase or withdrawal changes wallet cash once; deposits and refunds restore cash. A debit purchase can instead link an already confirmed expense payment with matching amount/date, in which case wallet cash is not changed again. Refunds of such linked payments must use the expense payment correction flow. There is currently no account-level bank feed or automatic duplicate matching.
- A correction is an immutable reversal entry. Refunds link to a purchase and count against the original purchase's period, even when the refund arrives later. A refunded purchase can only be reversed after its refunds are reversed.
- Each write requires a unique UUID `Idempotency-Key`; retries of the same request return the original result. Data is scoped by the signed-in user, including composite foreign keys and row-level security.

## Periods and warnings

Credit cycles end on the configured cutoff day, or the last day of shorter months. A purchase on cutoff belongs to the closing cycle. Due day is displayed separately and is not a bank-computed payment amount. Debit budgets run Monday–Sunday or calendar month in Asia/Manila. A warning appears in the PWA when period net spend reaches the chosen percentage or cap. A correction or setting change recalculates that state; there is no browser push or background alert worker in this change. The displayed last-update time is the latest card mutation, not a bank refresh.

The debit panel shows the shared wallet balance and a separate plan-derived safe-to-spend value. The latter protects scheduled expenses, minimum debt payments, reservations, savings, and buffer over the existing 30-day forecast. It never counts future income as spendable today. Multiple debit cards share the same wallet amount; it is not summed per card.

## API

Authenticated endpoints: `GET/POST /api/v1/cards`, `PUT /api/v1/cards/{id}`, `GET/POST /api/v1/cards/{id}/entries`, `POST /api/v1/card-entries/{id}/correct`. Card entry kinds are `Purchase`, `Refund`, `CreditPayment`, `DebitDeposit`, `DebitWithdrawal`; corrections are server-created. Refunds require `originalEntryId`; credit payment references require an existing `paymentId` whose amount and date match. Full card numbers, CVV, bank credentials, and bank-origin messages are never accepted as card fields.

## Remaining work before closing BG-41–BG-46

- Browser push and native device notifications are deferred. This release supplies in-app threshold state; BG-34 can be used if push is scoped separately later.
- Verify payment-link UI against real confirmed debt and expense payments, including corrections to those payments. The API validates explicit links but cannot infer that two independently entered transactions represent the same purchase.
- CI passed 155 .NET tests, Flutter analysis/tests, the EF migration check, container smoke and PWA build/deploy. Complete signed-in desktop and narrow mobile browser journeys with disposable accounts, including migration/export/deletion, cutoff rollover, refunds and safe-to-spend before merging. Native device checks are not a gate for this web release.
