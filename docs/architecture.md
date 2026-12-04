# Architecture and MVP decisions

## Approved stack and boundaries

Flutter with Dart and Riverpod communicates with a single ASP.NET Core .NET 10 deployment. Supabase handles authentication and PostgreSQL hosting. All financial mutations and calculations go through the API. EF Core with Npgsql uses a private `budgee` schema. Render hosts the container; no Azure dependency is introduced.

Modules live in one monolith: Identity (cash snapshot), Income (expected and confirmed events), Obligations (debts, expenses and payments), Planning (recurrence/forecasts), and Audit. Domain calculations have no I/O dependencies. Application coordinates commands via `IBudgetStore`; Infrastructure implements storage; Api supplies validated identity and HTTP behavior. A shared database/transaction boundary keeps cash, confirmations, and receipts atomic. Module folder boundaries are a first step; independent module assemblies are unnecessary for this slice.

## Online-first assumption

The technical specification permits connectivity for writes. MVP records are authoritative on the server. No SQLite sync engine, offline write queue, or cached offline balance is implemented. Network failures show a retry state. Retrying the same input uses a key stored securely by project and user, including after an app restart. This key is a deduplication receipt, not a queued financial operation. A later offline phase needs a sync protocol, conflict rules, encrypted data storage, and tests before enabling writes.

## Money, currency, and dates

Persist integer centavos (`bigint`) and calculate in checked C# `long` arithmetic. Dart parses and formats integer minor units without `double`. PHP is the only currency in this slice. Each input amount is bounded to 1,000,000,000,000 minor units. Locale/currency preference changes require a later conversion and migration design.

Income/due dates are local calendar dates (`DateOnly` / PostgreSQL `date`) in Asia/Manila. Confirmation/audit instants are UTC `DateTimeOffset`. This clarifies the specification's UTC requirement for timestamps without shifting a calendar bill date across timezones. Monthly recurrence retains its original anchor, clamping month ends. Semimonthly means the 15th and final day. Irregular events use one-off entry.

Recurring income/expenses materialize events up to one year from creation. Historical events are not modified. A daily scheduled job (BG-33, see [scheduled jobs](scheduled-jobs.md)) keeps active recurring series materialized one year ahead; it only adds expected/unpaid events and never confirms income or payments. Debt creation schedules only its next minimum obligation. Future creditor dates and interest changes need explicit user entry; interest accrual/payoff predictions are not calculated.

## Financial rules

- Opening cash is a current confirmed snapshot. Received income adds to it once. Confirmed payments subtract from it once. Historical cash is not reconstructed from this snapshot.
- A date passing never confirms income or payment. Payments are immutable records and can be partial, up to the scheduled unpaid amount and confirmed cash. Reversals/adjustments are not exposed yet.
- A debt payment reduces the manually recorded outstanding balance by that amount. This preview does not split interest and principal; users must not treat this as a creditor statement. Principal/interest allocation and balance adjustments are a follow-up requirement.
- Reservations earmark money for a specific unpaid obligation and do not move bank funds. They cannot exceed unpaid amount or total confirmed cash. Reservations outside the horizon still protect safe-to-spend cash.
- Safe-to-spend subtracts all active reservations, unreserved obligations inside the horizon, buffer and planned savings. This is more conservative than protecting essentials/minimums alone: known discretionary commitments are protected too. Expected income never increases spendable money today.
- Forecast starts at confirmed cash. Due outflows precede expected income on the same date, ordered essentials → debt minimums → other expenses → expected income, then by stable ID. Overdue unpaid items are considered due today. Received income is already in cash, and paid obligations are excluded, preventing duplicate deductions.
- Each negative projected balance after an obligation creates a warning with its date, obligation ID, and total projected deficit at that point. Later income does not remove earlier warnings. Confirmed-only balances remain separate in each timeline line.
- Extra savings guidance is zero if any projected shortage exists. Otherwise it is bounded by current safe-to-spend and the lowest projected balance after existing buffer/savings. Goals and transfers are not implemented.
- Read forecasts use repeatable-read snapshots. Writes use one transaction and a per-user PostgreSQL advisory lock. A UUID idempotency key is bound to method, path, and normalized input; mismatched reuse returns 409. Confirmation, cash, immutable payment, audit and response receipt commit together.

## Security

The API verifies signature, expiry, issuer, audience, registered-user `sub`, and role. Anonymous Supabase sessions are rejected. Use asymmetric ES256/RS256 Supabase signing keys; legacy HS256 is intentionally unsupported. A standard Microsoft ConfigurationManager caches/refreshes the JWKS public keys. No service-role key or JWT signing secret is needed.

Only the authenticated `sub` determines ownership. EF queries are filtered by that ID; saves validate ownership; composite foreign keys enforce tenant matching. PostgreSQL FORCE RLS independently filters by server-set `budgee.user_id`. The connection interceptor sets it on every opened connection, and default Npgsql pooling resets settings on return. Do not use `No Reset On Close=true`. Runtime uses the restricted `budgee_api` role, never a superuser/BYPASSRLS role. Immutable receipts, audit and payment tables receive only SELECT/INSERT grants.

BG-11 validates explicit boolean `is_anonymous=false` and a nonempty `session_id`, rejecting missing/ambiguous registered-session claims. Every synchronous/asynchronous EF save validates ownership and append-only facts. A runtime-only connection interceptor audits the actual database role, memberships, ownership, table/column grants, owner-only history and each table's FORCE RLS and exact tenant read/write policy before data access. Schema-owner migration contexts do not use this interceptor. Policy shape is verified against the reviewed PostgreSQL 17 migration; an alternate policy requires explicit implementation review and tests. Runtime grants are never repaired automatically.

Mobile sessions and retry keys use platform secure storage. Android backups and release cleartext HTTP are disabled. Debug HTTP is limited in app configuration to loopback and emulator hosts. Tokens, financial request/response bodies, SQL and exception messages are not logged. Responses use no-store and request IDs. Rate limits are per user per instance; distributed quotas and authentication abuse controls belong in later hosting/Supabase configuration.

EF Core, Npgsql and bearer-handler diagnostics are disabled in code even if deployment configuration requests more verbose logging for their subcategories. Unexpected request failures log only the exception type and request ID. This restriction applies to the API's logger pipeline; do not separately enable database statement logging, HTTP body logging or external token capture. BG-11 automated evidence and remaining live-provider checks are recorded in [security validation](bg-11-validation.md).

## Foundation verification boundary

The existing layer/module projects and financial behavior are preserved. `scripts/validate-foundation.sh` checks locked dependencies, Release builds, domain/API/PostgreSQL tests, migration model drift and Flutter formatting/analysis/widget tests. `scripts/smoke-container.sh` verifies the deployable image and reapplies generated migration SQL against disposable PostgreSQL. These are development checks, with no runtime migrations or changes to existing user databases. [Validation](validation.md) records the baseline, actual results and unverified device/provider/deployment steps; [coverage](requirements-coverage.md) keeps unfinished product requirements separate.

## References

- [Supabase JWT/JWKS validation](https://supabase.com/docs/guides/auth/jwts)
- [ASP.NET Core bearer validation](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0)
- [Supabase Flutter session storage](https://pub.dev/packages/supabase_flutter)
- [Secure storage platform setup](https://pub.dev/packages/flutter_secure_storage)
