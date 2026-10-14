# Budgee Technical Specifications

**Product:** Budgee by TechCoeur  
**Document version:** 1.0  
**Date:** October 10, 2026  
**Status:** Proposed for implementation  
**Source:** [Budgee Business Requirements Document](Budgee_Business_Requirements_Document.md)

## 1. Purpose

This document translates Budgee’s business requirements into an implementable technical design for a cash-outflow-first MVP. It defines the system boundary, recommended architecture, domain model, calculation rules, APIs, security requirements, testing strategy, and delivery sequence.

No application source code or existing runtime architecture was found in the project. The design below is therefore a proposed baseline, not a description of an existing system.

## 2. MVP Technical Goals

The MVP must allow a user to:

1. Record confirmed and expected income.
2. Record debts, minimum payments, interest, and due dates.
3. Record essential, discretionary, fixed, variable, and recurring expenses.
4. View a date-aware cash-flow forecast.
5. Receive a proposed payment allocation.
6. Reserve money virtually for future obligations.
7. See safe-to-spend money and the calculation breakdown.
8. Detect projected shortages before due dates.
9. Confirm payments and recalculate the plan.
10. Override recommendations while retaining a clear audit trail.

The MVP will use manual data entry. It will not connect to banks, initiate payments, or claim that virtual reservations move real money.

## 3. Recommended Baseline Architecture

### 3.1 Technology choices

| Layer | Recommendation | Reason |
|---|---|---|
| Mobile client | Flutter with Dart | One mobile codebase for iOS and Android |
| API | TypeScript with NestJS or Fastify | Typed, modular service layer |
| Database | PostgreSQL | Relational integrity for financial records and schedules |
| Authentication | Managed OAuth/password provider with short-lived access tokens | Reduces security-sensitive custom code |
| Background jobs | Managed queue or scheduled worker | Forecast refreshes, reminders, and weekly reports |
| Notifications | Firebase Cloud Messaging and Apple Push Notification service | Cross-platform push delivery |
| Hosting | Managed container or serverless platform | Low operational overhead for MVP |
| Observability | Structured logs, error tracking, metrics, audit events | Required for financial calculations and support |

These are defaults. The implementation team may substitute equivalent technologies if the same security, portability, and testability requirements are met.

### 3.2 Logical components

```text
Mobile App
   |
API Gateway / Application API
   |-- Identity and User Profile
   |-- Income Service
   |-- Obligation Service
   |-- Payment Plan Service
   |-- Forecast and Calculation Engine
   |-- Reservation Service
   |-- Reporting and Notification Service
   |-- Audit Service
   |
PostgreSQL       Job Queue / Scheduler       Push Provider
```

The calculation engine should be a pure domain module with no database or network dependencies. This makes forecasts deterministic and easy to test.

## 4. System Boundaries

### 4.1 Inside the MVP

- User account and profile.
- Currency and timezone preferences.
- Manual income, expense, debt, and payment records.
- Recurrence rules for expected events.
- Forecast generation.
- Payment recommendations.
- Virtual reservations.
- Safe-to-spend and shortage warnings.
- User confirmation and overrides.
- Calculation and change audit events.

### 4.2 Outside the MVP

- Bank account aggregation.
- Automatic transaction matching.
- Real-money transfers or bill payments.
- Credit scoring and creditor negotiation.
- Investment, tax, and cryptocurrency features.
- Social leaderboards.

## 5. Domain Model

All monetary values must be stored as integer minor units (for example, centavos) plus an ISO 4217 currency code. Never use binary floating-point values for financial calculations.

### 5.1 Core entities

| Entity | Purpose | Key fields |
|---|---|---|
| User | Account owner | `id`, `email`, `timezone`, `currency`, `created_at` |
| IncomeSource | Expected or recurring inflow | `id`, `user_id`, `name`, `amount_minor`, `frequency`, `next_expected_at`, `status` |
| IncomeEvent | A dated expected or received inflow | `id`, `source_id`, `amount_minor`, `scheduled_at`, `received_at`, `status` |
| Obligation | A debt, bill, or expense commitment | `id`, `user_id`, `type`, `name`, `priority`, `essential`, `recurrence`, `status` |
| ObligationEvent | A dated amount due | `id`, `obligation_id`, `amount_minor`, `due_at`, `status`, `confirmed_at` |
| DebtDetails | Debt-specific information | `obligation_id`, `balance_minor`, `minimum_payment_minor`, `interest_rate_bps` |
| ExpenseDetails | Expense-specific information | `obligation_id`, `category`, `fixed_or_variable` |
| Payment | A user-confirmed outflow | `id`, `obligation_event_id`, `amount_minor`, `paid_at`, `source` |
| Reservation | Virtual allocation against an obligation | `id`, `user_id`, `obligation_event_id`, `amount_minor`, `status` |
| Plan | Versioned generated financial plan | `id`, `user_id`, `as_of`, `horizon_end`, `version`, `status` |
| PlanAllocation | Proposed or accepted funding allocation | `id`, `plan_id`, `obligation_event_id`, `amount_minor`, `funding_event_id`, `status` |
| ForecastSnapshot | Reproducible calculation output | `id`, `plan_id`, `calculation_input_hash`, `output_json`, `created_at` |
| SavingsGoal | Future savings target | `id`, `user_id`, `name`, `target_minor`, `current_minor`, `target_at`, `status` |
| AuditEvent | Traceable financial change | `id`, `user_id`, `actor`, `event_type`, `entity_type`, `entity_id`, `payload`, `created_at` |

### 5.2 Status values

Use explicit enums rather than free-form strings:

- Income event: `EXPECTED`, `RECEIVED`, `CANCELLED`.
- Obligation event: `SCHEDULED`, `RESERVED`, `PARTIALLY_PAID`, `PAID`, `OVERDUE`, `CANCELLED`.
- Reservation: `ACTIVE`, `RELEASED`, `CONSUMED`.
- Plan: `DRAFT`, `PROPOSED`, `ACCEPTED`, `SUPERSEDED`.

### 5.3 Data integrity

- Every tenant-owned record includes `user_id` directly or through a constrained parent.
- Foreign keys use restrictive deletion by default.
- Amounts must be nonnegative; refunds or reversals use separate signed ledger events.
- Due dates and timestamps are stored in UTC; user-facing dates use the user’s timezone.
- Recurring schedules generate dated events; they do not mutate historical events.
- Confirmed payments are immutable financial facts; corrections create reversal or adjustment events.

## 6. Forecast and Cash-Flow Engine

### 6.1 Inputs

The engine accepts:

- Confirmed available funds as of a timestamp.
- Received income events.
- Expected income events, marked separately.
- Scheduled obligation events.
- Confirmed payments.
- Active reservations.
- Protected buffer amount.
- Planned savings allocations.
- User priority overrides.
- Forecast start and end dates.

### 6.2 Event timeline

The engine creates a chronological stream of dated inflows and outflows. Events on the same date are processed in this order:

1. Confirmed opening balance.
2. Confirmed income.
3. Required and essential outflows.
4. Existing reservations and planned allocations.
5. Discretionary outflows.
6. Expected income, displayed as projected rather than confirmed.

The implementation must document the exact same-day ordering used by the product and test it explicitly.

### 6.3 Allocation priority

Default priority, from highest to lowest:

1. Essential living expenses.
2. Required debt minimums.
3. Other due obligations.
4. Protected buffer.
5. Planned savings.
6. Additional debt repayment.
7. Discretionary spending.

Users may override recommendations. An override must not silently change an obligation’s required amount or mark it paid.

### 6.4 Safe-to-spend

```text
safeToSpend = confirmedAvailableFunds
            - activeReservedObligations
            - plannedEssentialExpenses
            - requiredDebtPayments
            - protectedBuffer
            - plannedSavings
```

The engine must use obligation identifiers to prevent an amount from being deducted both as a reservation and as a scheduled outflow. If any earlier point in the forecast becomes negative, the result must include a shortage warning even if the final balance is positive.

### 6.5 Forecast output

```json
{
  "currency": "PHP",
  "asOf": "2026-10-10T09:00:00Z",
  "horizonEnd": "2026-11-10T23:59:59Z",
  "confirmedAvailableMinor": 3000000,
  "safeToSpendMinor": 700000,
  "lowestProjectedBalanceMinor": 250000,
  "shortages": [],
  "allocations": [],
  "breakdown": {
    "reservedObligationsMinor": 0,
    "essentialExpensesMinor": 1200000,
    "requiredDebtPaymentsMinor": 800000,
    "protectedBufferMinor": 200000,
    "plannedSavingsMinor": 100000
  },
  "assumptions": []
}
```

## 7. API Specification

All APIs are versioned under `/api/v1`, require authenticated access, and return a request or correlation ID.

### 7.1 Endpoints

| Method | Path | Purpose |
|---|---|---|
| `GET` | `/me` | Retrieve profile and preferences |
| `PATCH` | `/me` | Update timezone, currency, and preferences |
| `GET` | `/income-sources` | List income sources |
| `POST` | `/income-sources` | Create an income source |
| `POST` | `/income-events/:id/confirm` | Confirm received income |
| `GET` | `/obligations` | List debts and expenses |
| `POST` | `/obligations` | Create an obligation |
| `PATCH` | `/obligations/:id` | Update an obligation |
| `GET` | `/obligation-events` | List upcoming obligation events |
| `POST` | `/obligation-events/:id/pay` | Confirm a payment |
| `POST` | `/reservations` | Create a virtual reservation |
| `DELETE` | `/reservations/:id` | Release a reservation |
| `POST` | `/plans/recalculate` | Generate a forecast and proposed plan |
| `GET` | `/plans/current` | Retrieve current plan and breakdown |
| `PATCH` | `/plans/:id/allocations/:allocationId` | Override an allocation |
| `POST` | `/affordability-checks` | Simulate a potential purchase |

### 7.2 Error format

```json
{
  "error": {
    "code": "FORECAST_INPUT_INVALID",
    "message": "The protected buffer cannot be negative.",
    "details": [{"field": "protectedBufferMinor", "reason": "must_be_nonnegative"}],
    "requestId": "req_123"
  }
}
```

Use stable machine-readable codes. Do not expose stack traces or sensitive financial data in errors.

### 7.3 Idempotency

Payment confirmation, income confirmation, reservation creation, and plan acceptance must support an `Idempotency-Key` header. Repeated requests with the same key return the original result.

## 8. Mobile Application Structure

### 8.1 Primary screens

- **Home:** safe-to-spend, next payday, shortage alerts, and upcoming obligations.
- **Planner:** chronological cash-flow timeline, proposed allocations, and reservations.
- **Debts:** debts, minimums, balances, due dates, and optional strategy information.
- **Expenses:** recurring and variable expenses with essential/discretionary classification.
- **Progress:** savings, debt progress, and later weekly reports.
- **Settings:** currency, timezone, reminders, privacy, export, and deletion.

### 8.2 Client state rules

- Server calculations are authoritative.
- The client may optimistically update form state, but must refresh the plan after every financial mutation.
- Stale plans display their calculation timestamp and a refresh action.
- Offline-created financial mutations must not be silently merged; MVP may require connectivity for writes.
- Loading, empty, shortage, and calculation-error states must each have an explicit UI.

## 9. Security and Privacy

- Use managed authentication with MFA support where available.
- Enforce authorization on every API request and query by authenticated `user_id`.
- Encrypt data in transit and at rest.
- Store secrets only in a managed secret store.
- Do not log balances, debt names, income amounts, tokens, or notification content.
- Apply rate limits to authentication, mutation, and affordability endpoints.
- Record security-relevant and financial mutation audit events.
- Provide account export and deletion workflows.
- Push notifications should use privacy-safe text such as “You have an upcoming financial reminder.”
- The product must state that forecasts are estimates and not financial, legal, or tax advice.

## 10. Background Processing

The worker system should support:

- Recurring event generation.
- Daily shortage and upcoming-due-date evaluation.
- Reminder scheduling according to user preferences.
- Weekly report generation in the user’s timezone.
- Stale plan detection and recalculation prompts.

Jobs must be idempotent, retryable, observable, and safe to run more than once. Failed jobs go to a dead-letter queue with an operator-visible reason.

## 11. Testing Requirements

### 11.1 Unit tests

Test money arithmetic, recurrence expansion, same-day ordering, allocation priority, reservation handling, safe-to-spend, shortages, overrides, and timezone boundaries.

### 11.2 Property and invariant tests

The engine must preserve these invariants:

- Confirmed funds never include expected income.
- A confirmed payment cannot increase an obligation balance.
- Safe-to-spend never includes protected funds.
- No obligation is deducted twice.
- A shortage is reported when any required event cannot be funded at its due time.
- Recalculating identical inputs produces identical outputs.

### 11.3 Integration tests

Cover authentication, tenant isolation, database constraints, idempotent confirmations, plan versioning, and audit events.

### 11.4 End-to-end tests

Cover onboarding, adding a payday and debt, generating a plan, reserving money, confirming a payment, handling a shortage, and running an affordability check.

### 11.5 Security tests

Test authorization bypass, injection, sensitive logging, rate limits, token expiration, export, deletion, and notification privacy.

## 12. Observability and Operations

Track:

- Forecast calculation duration and failure rate.
- Plan recalculation frequency.
- Number and age of stale plans.
- Shortage detection and resolution events.
- Payment confirmation failures.
- Background job success, retry, and dead-letter counts.
- API latency and error rates.

Use structured logs with correlation IDs. Alerts should be based on actionable thresholds and must not include personal financial values.

## 13. Delivery Plan

### Phase 0 — Foundation

Choose the final stack, create the repository, configure environments, authentication, database migrations, CI, linting, formatting, secret management, and observability.

### Phase 1 — Financial records

Implement profile, currency/timezone, income sources/events, obligations, recurring schedules, debts, expenses, and payment confirmations.

### Phase 2 — Cash-flow engine

Implement event expansion, date-aware forecasting, priority allocation, safe-to-spend, shortage detection, reservations, deterministic snapshots, and calculation tests.

### Phase 3 — Core product experience

Implement onboarding, Home, Planner, Debts, Expenses, calculation breakdowns, plan review, overrides, and recovery states.

### Phase 4 — Hardening

Complete security review, data export/deletion, accessibility, performance testing, migration backups, analytics consent, and beta release validation.

### Phase 5 — Post-MVP extensions

Add savings goals, reminders, weekly reports, debt strategies, affordability simulation, and achievements in that order unless user research changes the priority.

## 14. Definition of Done for MVP

- A new user can enter a realistic financial dataset without developer assistance.
- The system produces a reproducible date-aware plan.
- Required payments and essentials are protected by default.
- Safe-to-spend includes a visible breakdown and never double-counts reservations.
- Shortages identify the date, amount, and affected obligation.
- Users can review, override, reserve, release, and confirm payments.
- All financial mutations are authorized, idempotent where required, and auditable.
- Calculation, integration, end-to-end, accessibility, and security checks pass.
- No bank connection or automatic payment behavior is implied or enabled.

## 15. Open Decisions

1. Final mobile and backend stack.
2. Whether MVP supports accounts without email/password, such as passkeys or social login.
3. Supported currencies at launch; PHP is used in the BRD examples.
4. Default forecast horizon and protected-buffer setup flow.
5. Whether variable expenses are entered as recurring estimates, manual events, or both.
6. Exact same-day event ordering and treatment of expected income.
7. Notification provider and reminder lead times.
8. Hosting region, retention policy, and compliance review.
9. Whether affordability simulation is included in MVP or Release 2.

