# API contract — foundation v0.1

All financial endpoints are under `/api/v1`. Send a registered user's Supabase access JWT in `Authorization: Bearer ...`. No user ID is accepted from request bodies. Dates are `YYYY-MM-DD` in Asia/Manila, money is integer PHP centavos. Successful writes return `{ "id": "UUID" }` with 200. Lists contain only this user's records. This first contract uses focused debt/expense routes rather than the specification's generic creation route.

The API accepts only ES256/RS256 signatures from the configured project's JWKS, the exact project issuer, audience `authenticated`, and an unexpired token (30-second clock tolerance). `sub` and `session_id` must each be a single nonempty UUID, `role` must be a single `authenticated` claim, and `is_anonymous` must be a single JSON boolean `false`. Missing, duplicate, malformed or anonymous claims return 401. Legacy HS256, unsigned, tampered, future and expired tokens are rejected; there is no development authentication bypass. This is local JWT validation, not a per-request provider session/revocation lookup.

Financial writes require a nonempty UUID `Idempotency-Key`. Keep it when retrying identical input after a lost response. Reusing it for a different method, path, or normalized payload returns 409. Change the key when intentionally creating a new operation. The mobile app persists pending keys securely. Concurrent writes and cash updates are serialized for each user in PostgreSQL. Privacy acknowledgment is an idempotent version upsert; deletion request is an idempotent job request after password verification and explicit confirmation.

## Privacy and deletion (BG-29)

Financial routes require acknowledgment of the current notice version; otherwise they return 428 `PRIVACY_NOTICE_REQUIRED`. Export and deletion remain available without acknowledgment. The API checks durable deletion state on every financial request, including reads; pending and completed accounts receive 409 `ACCOUNT_DELETION_PENDING`. The financial write path repeats the check under its per-user advisory lock.

| Method | Route | Behavior |
|---|---|---|
| GET | `/privacy/consent` | Latest `{noticeVersion, acceptedAt}` or `null` |
| POST | `/privacy/consent` | `{ "noticeVersion": "2026-12-04-draft-1" }`; records UTC acknowledgment |
| GET | `/me/export` | Versioned JSON snapshot including latest acknowledgment, with no-store headers |
| GET | `/me/deletion` | `{ "phase": "active\|pending\|provider_deleted\|completed" }` while a bearer is valid |
| POST | `/me/deletion` | `{ "password": "...", "confirmation": "DELETE" }`; verifies password with Supabase and queues deletion; returns phase |

Deletion uses a separate database worker role and a backend-only Supabase service role key. Provider deletion precedes active-data removal. Failed jobs remain leased for a bounded interval and retry; the completed UUID tombstone remains for restore reconciliation. A JWT may stay cryptographically valid after provider deletion, but the API checks the tombstone before serving financial routes. Operator configuration and retention decisions are in [privacy proposal](privacy-retention-draft.md).

| Method | Route | Behavior |
|---|---|---|
| GET | `/me` | Wallet/preferences; 404 before opening setup |
| POST | `/me` | Create opening confirmed funds exactly once; subsequent setups return 409 |
| GET | `/income-events` | Materialized expected/received income events |
| GET | `/income-events/page?limit=100&afterId=UUID` | Stable tenant-scoped income event page |
| GET | `/income-sources` | Income series summarized from their events |
| POST | `/income-sources` | Create one-off/recurring expected income |
| POST | `/income-events/{id}/confirm` | Record received income once and add to confirmed cash |
| POST | `/income-events/{id}/receive` | Record actual received amount and local receipt date |
| PUT | `/income-events/{id}` | Edit a future, unconfirmed event |
| DELETE | `/income-events/{id}` | Soft-cancel a future, unconfirmed event |
| PUT | `/income-sources/{id}` | Edit upcoming source amount/name, cancel its future events, or set `isPayday` for future events |
| POST | `/income-sources/{id}/extend` | Idempotently extend recurring events to the supported horizon |
| GET | `/debts` | Recorded balances, minimums, APR basis points |
| GET | `/debts/page?limit=100&afterId=UUID` | Stable tenant-scoped debt page |
| POST | `/debts` | Create debt and next minimum-payment obligation |
| PUT | `/debts/{id}/future` | Change future debt terms and unpaid schedule. BG-63: both create and change accept optional `endsOn`, `endFeeMinor`, `endFeeLabel` and `endFeeReplacesLast` (see below) |
| POST | `/debts/{id}/balance-correction` | Record a reasoned principal-balance correction |
| GET | `/debts/{id}/extra-payment-guidance` | 90-day protected optional repayment amount |
| GET | `/debts/strategy?strategy=Snowball\|Avalanche&monthlyExtraMinor=N` | BG-36 read-only payoff order, safe extra repayment now, and payoff estimates when all terms are known. See [debt strategies](debt-strategies.md) |
| GET | `/debt-balance-corrections`, `/debt-balance-corrections/page` | Immutable correction history |
| POST | `/expenses` | Create one-off/recurring expense obligations |
| PUT | `/expenses/{id}/future` | Edit this and later eligible expense occurrences |
| POST | `/expenses/{id}/cancel-future` | Cancel unpaid future expense occurrences |
| GET | `/obligations` | Dated debt/expense obligations, paid and reserved amounts |
| GET | `/obligations/page?limit=100&afterId=UUID` | Stable tenant-scoped obligation page |
| POST | `/obligations/{id}/pay` | Immutable partial/full payment and confirmed cash reduction |
| POST | `/debts/{id}/extra-payment` | Additional debt repayment subject to safe-to-spend check |
| POST | `/debts/{id}/payments` | BG-56 record a payment already made on this debt, optionally against one of its scheduled payments, with reference and private receipt. See [debt payments](debt-payments.md) |
| GET | `/debts/{id}/payments` | BG-56 payment history for one debt, with linked corrections; never includes receipt bytes |
| GET | `/debts/{id}/report?from=YYYY-MM-DD&to=YYYY-MM-DD` | BG-56 deterministic period report; defaults to the current month to date; up to one year |
| GET | `/payments/{id}/receipt` | BG-56 owner-only receipt image (`no-store`); 404 for anyone else |
| PUT | `/obligations/{id}/reservation` | Replace virtual reserved amount; zero releases it |
| GET | `/payments` | Recorded payment confirmations |
| GET | `/payments/page?limit=100&afterId=UUID` | Stable tenant-scoped payment page |
| GET | `/payment-corrections`, `/payment-corrections/page` | Immutable payment-correction history |
| POST | `/payments/{id}/reverse` | Fully reverse an untouched payment |
| POST | `/payments/{id}/correct` | Record a partial refund or adjustment |
| GET | `/plans/current?horizonEnd=YYYY-MM-DD` | Consistent forecast snapshot, defaults to today + 30 days; max 90 days |
| GET | `/plans/paydays?horizonEnd=YYYY-MM-DD` | BG-55 read-only payday intervals, defaults to today + 62 days; max 90 days. See [planning](planning-funding.md#payday-intervals-bg-55) |
| GET | `/milestones` | BG-38 progress counts, earned milestones (hidden when turned off), pause status and rules. See [milestones](milestones.md) |
| POST | `/milestones/evaluate` | Idempotent evaluation from verified records; returns `{awarded, restored, withdrawn, paused}` |
| GET, PUT | `/milestone-settings` | `{ "enabled": true }`; turns milestones on or off |
| GET | `/simulations/affordability?amountMinor=N&on=YYYY-MM-DD&horizonEnd=YYYY-MM-DD` | BG-37 read-only "Can I afford this?" preview; `on` defaults to today, `horizonEnd` to today + 30 days. No Idempotency-Key; nothing is saved. Limited to 30 calls per user per minute. See [affordability](affordability.md) |

`GET /health/live` and `/health/ready` are anonymous, expose no financial data, and return minimal status. Readiness checks the migrated wallet table and actual restricted-role/FORCE RLS/policy/grant configuration. Unsafe database permissions or policies return 503 on readiness and a sanitized 500 on financial requests; the API does not change privileges to repair them.

## Write payloads

Opening wallet (`POST /me`):
```json
{ "availableMinor": 3000000, "bufferMinor": 200000, "plannedSavingsMinor": 100000 }
```

Income (`POST /income-sources`):
```json
{ "name": "Salary", "amountMinor": 4000000, "firstOn": "2026-10-15", "frequency": "Semimonthly", "isPayday": true }
```

`isPayday` defaults to `true`. Set it to `false` for side income that should count toward a payday period without starting a new one.

Supported frequency: `Once`, `Weekly`, `Biweekly`, `Semimonthly`, `Monthly`. Semimonthly starts on the 15th or last day. Creation dates must be today through one year ahead. Examples use October 2026; replace with current dates when testing later.

Expense (`POST /expenses`):
```json
{ "name": "Rent", "amountMinor": 1200000, "firstOn": "2026-10-15", "frequency": "Monthly", "essential": true }
```

Debt (`POST /debts`):
```json
{ "name": "Loan", "balanceMinor": 10000000, "minimumMinor": 800000, "annualRateBps": 1200, "dueOn": "2026-10-22" }
```

`annualRateBps: 1200` is 12% per year. No interest accrual is automatically inferred. The scheduled minimum cannot exceed the entered balance.

Payment (`POST /obligations/{id}/pay`) and reservation (`PUT /obligations/{id}/reservation`):
```json
{ "amountMinor": 500000 }
```

Payment must be positive and normally within the unpaid scheduled amount and confirmed cash. Debt payments require an explicit principal/interest/fees split summing to the payment, or `allocationUnknown: true`; only stated principal reduces the debt balance. An expense may instead use `reportedActual: true` with a reason to close at its actual total, including an overrun that records negative cash. `actualOn` records the user's local payment date; the server retains the UTC confirmation instant. Reservation may be zero and cannot exceed the unpaid amount or total confirmed cash. See [financial records](financial-records-release1.md) for correction and variance behavior.

The paged list routes return `{ "items": [...], "nextCursor": "UUID-or-null" }`. Cursors are the last returned record ID, ordered by UUID, scoped by the authenticated tenant and valid only for that list. Use `nextCursor` as `afterId`; page sizes are 1–200. For a quiescent dataset, walking the cursor returns every row once. Concurrent inserts are not part of a snapshot; reload from the first page to observe them. The mobile records screen walks every page rather than truncating its list. Forecast input still fails visibly above its supported 5,000-record ceiling; it never computes from a partial list.

The compatibility `/income-events/{id}/confirm` route confirms the expected amount as received today. Prefer `/receive` with `{ "actualAmountMinor": 1950000, "receivedOn": "2026-11-15" }` to record the amount and local calendar date actually received. The actual amount updates confirmed cash exactly once; the expected amount remains intact. Source/series creation IDs identify a series; use the paged event list for event IDs.

Future, unconfirmed income may be edited or soft-cancelled. Received events are immutable. Recurring source creation retains its original calendar anchor (including month end); `/extend` adds missing dates through today plus 366 days without altering existing or received rows. Manual irregular income is represented by `Once` dated events. Legacy receipt dates that were never recorded remain unknown after migration; they are not inferred from the expected date. Mutation receipts are retained indefinitely until an owner-reviewed archival design can guarantee retry safety; no cleanup job currently removes them.

## Errors and response fields

Business errors return:
```json
{ "error": { "code": "OVERPAYMENT", "message": "Payment exceeds the remaining scheduled amount.", "requestId": "..." } }
```

400 is invalid input or missing idempotency; 401 is invalid/missing token; 404 includes another user's inaccessible record; 409 is a business conflict; 429 is a rate limit; 500 contains a sanitized message. Malformed JSON/binding errors may use ASP.NET Core's empty 400 response. Mobile displays a safe fallback. Responses include `X-Request-Id`, `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`.

Each authenticated user may make 120 financial requests per one-minute fixed window on each API instance, including reads and retries. A rejected request returns 429 with `RATE_LIMITED`, its request ID, and `Retry-After` seconds; it produces no financial mutation or receipt. Health endpoints remain available. PostgreSQL receipts and locks coordinate financial writes across instances; rate limits remain per instance and are not distributed abuse quotas.

Forecast includes `confirmedAvailableMinor`, `safeToSpendMinor`, `lowestProjectedBalanceMinor`, `suggestedSavingsMinor`, dated `timeline`, `shortages`, `breakdown`, and `assumptions`. Timeline amounts are signed (expected inflow positive, obligation outflow negative). Shortage amounts are total deficits at each due item; do not sum overlapping shortages as independent debts. See [architecture](architecture.md) for the exact formula and ordering.

## Loan end date and end-of-term payment (BG-63)

`POST /debts` and `PUT /debts/{id}/future` accept an optional `endsOn` (on or after the next due date) and, with it, an optional `endFeeMinor` with a `endFeeLabel` (up to 40 characters, for example Balloon payment, Final payment or Closing fee). Regular minimums are scheduled only up to `endsOn`, including by the scheduled horizon run. The end-of-term amount is a separate obligation (category `End of term`, named "<debt> · <label>") due on `endsOn`, protected in the plan and grouped on its payday like other dues. With `endFeeReplacesLast: true` it replaces the regular payment due on the end date; otherwise it is due on top of it. Changing the terms cancels the unpaid fee and schedules the new one; a fee already (part) paid is kept. As for every debt due, a debt with a zero recorded balance protects nothing, so paying the loan off releases the fee and a payment reversal restores it. Snowball/avalanche notes when a projected payoff is after a loan's end date.

## Bills & obligations (BG-62)

Bills are scheduled payments for home, family or work (utilities, rent or mortgage, internet and phone, insurance, school, subscriptions, other). They are not borrowed money: no balance, no payoff, and they never appear in `/debts`.

| Method | Path | Purpose |
|---|---|---|
| GET | `/bills` | One row per bill: `id` (the occurrence to edit), `name`, `category`, `amountMinor`, `isVariable`, `frequency`, `active`, `nextId`/`nextDueOn`/`nextRemainingMinor` (next unpaid occurrence), `lastPaidOn`, `overdueCount` |
| GET | `/bills/categories` | The allowed categories |
| POST | `/bills` | `{name, category, amountMinor, firstOn, frequency (Once, Monthly, Semimonthly, Weekly, Biweekly), isVariable}` |
| PUT | `/bills/{id}/future` | `{amountMinor, category, isVariable}` for unpaid future occurrences |
| POST | `/bills/{id}/cancel-future` | Stop the bill (unpaid future occurrences are cancelled) |

Each occurrence is an essential obligation with `isBill: true`. Mark one paid with `POST /obligations/{id}/pay`; a paid occurrence is no longer protected, so it is never set aside twice. Bills are protected in `/plans/current`, grouped on their payday in `/plans/paydays` with `type: "bills"`, and extended by the scheduled horizon run. Other expenses show as `type: "other"` (Expenses).

## Planned payments and set-asides (BG-65)

| Method | Path | Purpose |
|---|---|---|
| GET | `/planned-payments` | Plans with `status` (Active, Completed, Cancelled), `slots` (`on`, `amountMinor`, `accumulated`), `accumulatedMinor`, `remainingMinor`, `fixedFallsShort` and `interestSavedMinor` (debts with a known rate and regular minimum) |
| POST | `/planned-payments` | `{name?, debtId or obligationId, targetMinor, targetOn, mode: Even or Fixed, fixedMinor?}` |
| PUT | `/planned-payments/{id}` | Edit an active plan; the original start date is kept |
| POST | `/planned-payments/{id}/cancel` | Cancel; the set-aside returns to safe-to-spend |
| POST | `/planned-payments/{id}/complete` | `{amountMinor?, principalMinor?, interestMinor?, feesMinor?, allocationUnknown?, actualOn?}` records the payment (an extra debt payment, or a payment on the bill) and releases the set-aside |

Set-aside slots are today (the plan's start) and every payday after it and before the target date. Even splits the target across slots; Fixed sets aside a fixed amount per slot and, if that cannot reach the target in time, the last slot takes the rest. Slots are planning lines only (kind `SetAside`): they are protected in `/plans/current` (`breakdown.setAsideMinor`, ranked after the same day's income) and listed per payday in `/plans/paydays` as `setAsides`/`setAsideMinor`, separate from payables but included in `toSetAsideMinor`. Past slots are "accumulated" and stay protected until the payment is recorded. A bill covered by a plan is protected through the plan, not again on its due date. A plan stops protecting once its debt has no balance or its bill is paid or stopped. Completing checks the payment against safe-to-spend after the set-aside is released, so no money is protected twice.

## Optional AI commentary on debt reports (BG-57)

`GET /ai/commentary` (status, consent wording and version, daily limit and use), `POST /ai/consent` `{ consentVersion }`, `POST /ai/consent/withdraw`, and `POST /debts/{id}/report/commentary` `{ from, to }`. Off unless `Ai__AnthropicApiKey` is set and the user accepted the current wording. Only report figures are sent, nothing is stored. Details in `docs/debt-payments.md`.
