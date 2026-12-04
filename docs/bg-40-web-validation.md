# BG-40 card monitoring: PWA/web validation

Scope: BG-41–BG-46, responsive web/PWA. Manual entries only. Bank notifications and ingestion remain a future paid upgrade. Native iOS/Android and browser push are deferred.

## Automated acceptance evidence

| Ticket | Verified behavior | Evidence |
| --- | --- | --- |
| BG-41 | Credit and debit setup, per-card cap and warning settings, optional credit limit, safe field validation, and card/debt linkage | `CardApiTests.InvalidCardSetupAndExcessRefundDoNotMutateFinancialFacts`, `CardApiTests.CreditPaymentLinkNeverDeductsWalletTwice`, `card_guardrails_test.dart` form and credit summary widgets |
| BG-42 | Manual purchase, refund, credit payment link, debit expense payment link, idempotent retry and immutable correction | `CardApiTests.DebitActivityReconcilesWalletOnceAndIsTenantPrivate`, `CreditPaymentLinkNeverDeductsWalletTwice`, `DebitPurchaseCanLinkAnExistingExpensePaymentWithoutSecondCashDeduction`, `RefundAndCorrectionRecalculateWarningWithoutChangingAnotherCard` |
| BG-43 | Cutoff, leap/short month, year rollover, outstanding debt, estimated available credit and next recorded obligation | `CardWindowTests`, `CreditPaymentLinkNeverDeductsWalletTwice`, credit summary widget |
| BG-44 | Wallet changes once, shared recorded cash, safe-to-spend protects essentials and buffer and excludes future income | `DebitPurchaseCanLinkAnExistingExpensePaymentWithoutSecondCashDeduction` (including payment reversal), `DebitSafeToSpendProtectsEssentialsAndRejectsFutureIncome`, narrow PWA widget |
| BG-45 | Per-card near/cap in-app state, correction/refund recalculation and cap visible when early warning is disabled | `CapStateIsPerCardAndAlwaysVisibleWhenEarlyWarningsAreOff`, `RefundAndCorrectionRecalculateWarningWithoutChangingAnotherCard`, warning widgets |
| BG-46 | Auth-scoped API, no full card credentials, export inclusion, narrow PWA rendering | `DebitActivityReconcilesWalletOnceAndIsTenantPrivate`, `InvalidCardSetupAndExcessRefundDoNotMutateFinancialFacts`, `card_guardrails_test.dart` |

CI run: https://github.com/TechCoeur/Budgee/actions/runs/47277768852 (commit `3f750d9`). Budgee CI completed successfully: backend tests, EF pending-model check, container smoke, Flutter analysis and widget tests passed.

## Manual release gate

Use a disposable signed-in account in the PR preview. On desktop and a 360-pixel mobile viewport, create a debit card and a credit card linked to a test debt. Enter a purchase, refund and correction, confirm the card-specific warning and cash/debt effects, reload and inspect activity, test an existing payment link, and inspect account export and deletion. Use fake last-four digits only. No bank account or card credentials.

The API records entries as confirmed manual facts. There is no pending bank transaction feed or automatic matching. An existing linked expense/debt payment is corrected in its original payment flow. The spending summary nets linked payment corrections; card activity identifies linked records and directs correction to the original payment flow. Verify this against the signed-in preview before release.

Keep BG-41–BG-46 In Progress until the signed-in browser journey passes and the PR is merged. Native device validation is outside this release gate.
