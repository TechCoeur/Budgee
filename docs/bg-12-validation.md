# BG-12 onboarding and wallet preferences

Implementation work started November 15, 2026 (Asia/Manila) on `feat/bg-12-onboarding`, based on `main` at `ebb992a`.

## Implemented

- The starting-balance screen states that Budgee uses PHP and Asia/Manila and explains which cash amount to enter.
- Home guides a first-time user to add income, debts, and essential or other expenses, then review the forecast.
- Income, debts, and expenses are grouped in a Finance tab, with direct links to their existing forms.
- Wallet preferences allow updating the protected buffer and planned savings. The API explicitly rejects unsupported currency/timezone values and retains PHP / Asia/Manila.
- A user can correct confirmed cash by entering the amount currently held and a required reason. The API serializes this with other user writes, updates only the wallet snapshot, and creates an immutable audit event containing the reason and before/after amount. Historical income events and payments are unchanged. Idempotency keys make retries safe.
- Migration `BG12WalletAuditDetails` adds nullable reason and JSON detail fields to the existing audit table. No live database was migrated.

## Focused checks

| Check | Result |
| --- | --- |
| Backend test suite, disposable PostgreSQL | PASS (101 tests) |
| Flutter test suite | PASS (32 tests) |
| Live Supabase / Render migration or account journey | NOT RUN |

The new API case verifies preference updates, explicit rejection of USD/UTC, reasoned balance corrections, before/after audit details, unchanged recorded income/payments, conflict on key reuse with a different request, and safe identical retries. Widget coverage verifies the first-plan Finance navigation and the wallet settings/correction form.

Run the focused checks from the repository root:

```sh
dotnet test backend/Budgee.Tests/Budgee.Tests.csproj --filter FullyQualifiedName~WalletPreferencesAndCashCorrectionsAreAuditableAndIdempotent
cd mobile/budgee_app
flutter test test/widget_test.dart --plain-name 'first plan guide opens the Finance entry points'
flutter test test/widget_test.dart --plain-name 'wallet settings disclose supported locale and correction reason'
```

These checks use synthetic local data. Before applying the migration to Render, review it and run it through the existing manual migration process. The end-to-end onboarding flow still needs operator validation with a fresh test account and a final review of the resulting forecast. BG-12 remains In Progress until the full acceptance criteria have evidence.
