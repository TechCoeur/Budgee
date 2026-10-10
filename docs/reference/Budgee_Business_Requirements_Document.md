# Business Requirements Document (BRD)
## Budgee — Smart Cash Outflow Management Application

**Product:** Budgee by TechCoeur  
**Document version:** 1.0 — Draft  
**Date:** October 10, 2026  
**Status:** For review  
**Target platforms:** iOS and Android

---

## 1. Executive Summary

Budgee is a mobile-first personal financial management application designed to help individuals manage financial obligations, control cash outflows, reduce debt, and develop sustainable savings habits.

Unlike traditional budgeting applications that primarily track historical transactions, Budgee adopts a proactive cash-flow management approach. It helps users understand their financial position, plan upcoming payments, reserve funds for obligations, anticipate cash shortages, and determine how much they can safely spend.

### 1.1 Business vision

Empower individuals to take control of their finances through intelligent cash-flow planning, practical debt management, and motivating financial guidance.

### 1.2 Business mission

Make personal financial management accessible, understandable, and achievable, particularly for people who struggle with budgeting and multiple financial obligations.

### 1.3 Value proposition

> Budgee helps you make every payday work for you.

Budgee will differentiate itself by planning obligations around actual income schedules, prioritizing cash outflows by necessity and deadline, identifying shortages before they occur, calculating safe-to-spend money, and encouraging savings without compromising essentials.

## 2. Business Problem and Opportunity

### 2.1 Problem statement

| Problem ID | Business problem | Impact |
|---|---|---|
| BP-001 | Lack of visibility into upcoming obligations | Missed payments and penalties |
| BP-002 | Poor alignment between income dates and payment deadlines | Temporary cash shortages |
| BP-003 | Difficulty prioritizing multiple debts | Inefficient debt repayment |
| BP-004 | Inability to distinguish available money from committed funds | Overspending |
| BP-005 | Lack of sustainable savings habits | Financial vulnerability |
| BP-006 | Limited understanding of future cash-flow positions | Reactive decisions |
| BP-007 | Low motivation to maintain budgeting habits | Inconsistent management |
| BP-008 | Reliance on spreadsheets or fragmented tools | Incomplete visibility |

### 2.2 Opportunity

Create a financial management solution focused on cash-outflow planning rather than transaction recording alone. Budgee transforms income, expenses, and debt information into an actionable payment plan.

## 3. Business Objectives

| Objective ID | Business objective | Proposed success indicator |
|---|---|---|
| BO-001 | Improve visibility of obligations | Active users maintaining an updated payment schedule |
| BO-002 | Reduce missed payments | Reduction in user-reported missed payments |
| BO-003 | Improve cash-flow planning | Users maintaining a nonnegative projected cash balance |
| BO-004 | Encourage sustainable debt repayment | Users reducing outstanding debt |
| BO-005 | Promote consistent savings | Users contributing regularly to goals |
| BO-006 | Improve financial decisions | Usage of safe-to-spend and simulation features |
| BO-007 | Increase engagement | Weekly active users and retention |
| BO-008 | Improve financial confidence | User-reported confidence score |

Quantitative targets will be established after baseline measurement and user testing.

## 4. Project Scope

### 4.1 In scope

1. User registration and profile management.
2. Income and payday management.
3. Debt and loan management.
4. Recurring and variable expense management.
5. Cash-flow forecasting.
6. Payment schedule recommendations.
7. Virtual allocation and reservation of funds.
8. Safe-to-spend calculations.
9. Financial shortage detection.
10. Savings goal management.
11. Payment reminders and notifications.
12. Weekly financial reporting.
13. Basic achievements and gamification.
14. User-controlled adjustments to recommended plans.

### 4.2 Out of scope for the initial release

Direct banking integrations, automatic transactions, in-app bill payment, loan applications, credit scoring, investment or cryptocurrency management, automated debt negotiation, and tax preparation. The architecture should allow future integrations.

## 5. Target Users

### 5.1 Financially overwhelmed individual

An employed person managing multiple loans, credit cards, and household expenses who needs a simple answer to what must be paid, when, and what remains available.

### 5.2 Aspiring saver

Someone who can meet basic expenses but needs realistic savings recommendations, progress visibility, and encouragement.

### 5.3 Debt-reduction-focused user

Someone seeking to reduce multiple debts systematically and needing prioritization, projections, and progress tracking.

# 6. Business Requirements

Priority classifications: **Must Have** (core MVP), **Should Have** (important follow-on), and **Could Have** (future enhancement).

### 6.1 Income management

| ID | Business requirement | Priority |
|---|---|---|
| BR-001 | Users shall record multiple income sources. | Must Have |
| BR-002 | Users shall define income frequency and expected receipt dates. | Must Have |
| BR-003 | The system shall support weekly, biweekly, semimonthly, monthly, and irregular schedules. | Must Have |
| BR-004 | Users shall record actual income received. | Must Have |
| BR-005 | The system shall distinguish expected income from confirmed available funds. | Must Have |

### 6.2 Debt and loan management

| ID | Business requirement | Priority |
|---|---|---|
| BR-006 | Users shall record loans, credit cards, and other obligations. | Must Have |
| BR-007 | Each debt shall include balance, payment amount, due date, and interest information. | Must Have |
| BR-008 | Users shall distinguish minimum payments from additional payments. | Must Have |
| BR-009 | The system shall show upcoming debt payments. | Must Have |
| BR-010 | The system shall recommend payment priorities using due dates, minimums, and available funds. | Must Have |
| BR-011 | Users shall override recommended priorities. | Must Have |
| BR-012 | The system shall support snowball and avalanche strategies. | Should Have |
| BR-013 | The system shall calculate projected payoff timelines when sufficient data exists. | Should Have |

### 6.3 Expense management

| ID | Business requirement | Priority |
|---|---|---|
| BR-014 | Users shall record fixed and variable expenses. | Must Have |
| BR-015 | Users shall categorize expenses as essential or discretionary. | Must Have |
| BR-016 | Users shall define recurring expense schedules. | Must Have |
| BR-017 | Forecasts shall consider projected variable expenses. | Must Have |
| BR-018 | Users shall record actual expense payments. | Must Have |
| BR-019 | The system shall identify spending above planned allocations. | Must Have |

### 6.4 Smart cash-flow management

| ID | Business requirement | Priority |
|---|---|---|
| BR-020 | The system shall calculate projected balances using confirmed funds, expected income, and planned outflows. | Must Have |
| BR-021 | The system shall generate a schedule aligned with income dates and due dates. | Must Have |
| BR-022 | The system shall prioritize essentials and required debt payments before discretionary spending. | Must Have |
| BR-023 | The system shall identify projected shortages before deadlines. | Must Have |
| BR-024 | The system shall recommend adjustments when funds are insufficient. | Must Have |
| BR-025 | Users shall reserve funds virtually for upcoming obligations. | Must Have |
| BR-026 | The system shall calculate money available for discretionary spending. | Must Have |
| BR-027 | Relevant changes shall trigger recalculation of projections. | Must Have |
| BR-028 | The system shall distinguish scheduled, reserved, and confirmed-paid amounts. | Must Have |

### 6.5 Savings management

| ID | Business requirement | Priority |
|---|---|---|
| BR-029 | Users shall create savings goals. | Should Have |
| BR-030 | The system shall recommend savings allocations from projected remaining funds. | Should Have |
| BR-031 | Savings recommendations shall not compromise essentials or required debt payments. | Must Have |
| BR-032 | Users shall track savings progress. | Should Have |
| BR-033 | Users shall modify or suspend planned savings allocations. | Should Have |

### 6.6 Notifications and reports

| ID | Business requirement | Priority |
|---|---|---|
| BR-034 | The system shall notify users of upcoming payment deadlines. | Should Have |
| BR-035 | The system shall notify users when shortages are detected. | Should Have |
| BR-036 | Users shall configure reminder preferences. | Should Have |
| BR-037 | The system shall generate weekly financial summaries. | Should Have |
| BR-038 | Reports shall include expenses, payments, debt progress, and savings activity. | Should Have |
| BR-039 | Reports shall identify upcoming obligations and recommended actions. | Should Have |

### 6.7 Gamification

| ID | Business requirement | Priority |
|---|---|---|
| BR-040 | The system shall recognize positive financial behaviors through achievements. | Could Have |
| BR-041 | Users shall view financial progress milestones. | Should Have |
| BR-042 | The system shall provide motivational feedback based on verified activity. | Should Have |
| BR-043 | Gamification shall not encourage harmful spending or repayment decisions. | Must Have |

# 7. Core Business Rules

| Rule ID | Business rule |
|---|---|
| RULE-001 | Essential living expenses receive priority over discretionary spending. |
| RULE-002 | Required minimum debt payments are protected before additional repayments. |
| RULE-003 | Expected future income is not currently available money. |
| RULE-004 | Virtual reservations do not change actual bank balances. |
| RULE-005 | A payment is completed only after user confirmation or a verified transaction record. |
| RULE-006 | Savings recommendations consider obligations and projected shortages. |
| RULE-007 | A negative projected balance triggers a shortage warning. |
| RULE-008 | Users retain control over allocations and priorities. |
| RULE-009 | Financial changes trigger recalculation of affected forecasts. |
| RULE-010 | Recommendations never initiate payments or change creditor arrangements automatically. |
| RULE-011 | Rewards do not depend solely on saved or repaid amounts. |
| RULE-012 | Projections are not represented as guaranteed outcomes. |

# 8. Core Calculation Requirements

## 8.1 Safe-to-spend

**Safe-to-Spend = Confirmed Available Funds − Reserved Obligations − Planned Essential Expenses − Required Debt Payments − Protected Buffer − Planned Savings**

The engine must evaluate timing, prevent double deduction, and show a shortage warning rather than present a negative number as spendable funds.

| Component | Amount |
|---|---:|
| Confirmed available funds | ₱30,000 |
| Essential expenses | ₱12,000 |
| Required debt payments | ₱8,000 |
| Financial buffer | ₱2,000 |
| Planned savings | ₱1,000 |
| **Safe-to-Spend** | **₱7,000** |

## 8.2 Payment scheduling

The engine shall identify available funds and income schedules, retrieve upcoming obligations, protect essentials and minimum payments, evaluate due dates against cash availability, allocate funds, detect shortages, recommend adjustments, and present the proposed schedule for review. Obligations before the next payday must be explicitly considered.

## 8.3 Debt prioritization

Required payments are separated from optional additional repayments. When protected obligations and reserves are covered, Budgee may recommend snowball (smallest balance first) or avalanche (highest interest first). Users can select or override the strategy.

# 9. Key User Journeys

## 9.1 First-time onboarding

Register → select currency → enter available funds → add income and paydays → add debts → add recurring expenses → define essentials → calculate forecast → generate plan → review and confirm. The outcome is a view of obligations, shortages, and safe-to-spend funds.

## 9.2 Payday planning

The user records income received. Budgee updates confirmed funds, retrieves obligations, allocates money to upcoming essentials and minimum payments, updates reservations, recalculates safe-to-spend, and presents the next actions.

## 9.3 Recording a payment

The user selects a scheduled obligation, confirms amount and date, and marks it paid. Budgee updates reservations, remaining balance, forecast, and progress. It must not infer completion merely because a date has passed.

## 9.4 Shortage recovery

When a shortage is projected, Budgee explains the date and amount, identifies affected obligations, shows protected priorities, and suggests non-automatic options such as reducing discretionary allocations, using available reserves, or reviewing arrangements with the creditor.

## 9.5 Potential purchase

The user enters an amount in “Can I Afford This?”. Budgee simulates the outflow against the schedule and explains whether the purchase is safe, reduces safe-to-spend, or creates a shortage.

# 10. Functional Acceptance Criteria

| Area | Acceptance criteria |
|---|---|
| Income | Users can add, edit, confirm, and schedule multiple income sources; expected income is excluded from confirmed funds. |
| Debts | Users can store balance, minimum, due date, and interest; required payments appear in the plan. |
| Expenses | Users can classify, schedule, and confirm expenses; recurring items generate future outflows. |
| Forecast | The forecast is date-aware, recalculates after changes, and never double-counts an obligation. |
| Scheduling | Every planned obligation is assigned a funding context or shown as at risk. |
| Reservations | Users can reserve and release virtual funds; reservations are clearly distinct from bank balances. |
| Safe-to-spend | The result accounts for protected commitments and shows the calculation breakdown. |
| Shortages | A shortage includes date, amount, affected item, and actionable user-controlled options. |
| Overrides | Users can change recommended allocations and see the impact before confirming. |
| Privacy | Sensitive financial information is protected; users can export or delete their personal information. |

# 11. Non-Functional Requirements

- **Security:** secure authentication, least-privilege access, encrypted transport and storage, and no storage of bank credentials in the MVP.
- **Privacy:** clear consent, minimal collection, private notification content by default, export and deletion support.
- **Accuracy:** all calculations use deterministic, testable rules and disclose assumptions.
- **Usability:** plain language, accessible contrast and typography, supportive nonjudgmental tone, and usable on mobile screens.
- **Reliability:** financial changes are persisted safely and recalculation is repeatable.
- **Performance:** core dashboard and forecast interactions should feel immediate for a typical personal dataset.
- **Auditability:** changes to payments, confirmations, reservations, and overrides should be traceable.
- **Extensibility:** the data model and service boundaries should support future bank and notification integrations.

Specific performance, availability, and recovery targets will be established during solution design.

# 12. Proposed Release Roadmap

| Release | Focus | Features |
|---|---|---|
| **Release 1 — Financial Foundation** | Understand and organize obligations | Income, debts, expenses, payment scheduling, forecasting, reservations, safe-to-spend |
| **Release 2 — Financial Guidance** | Improve decisions | Savings goals, debt strategies, spending simulator, shortage recommendations |
| **Release 3 — Financial Engagement** | Build sustainable habits | Weekly reports, reminders, gamification, achievements |
| **Future releases** | Automation and integrations | Bank connectivity, verified transaction sync, advanced insights |

# 13. Business Success Metrics

Success should be evaluated using product and outcome measures: onboarding completion, percentage of users with a current plan, forecast recalculation usage, confirmed on-time payments, shortage detection and resolution, safe-to-spend engagement, debt reduction, savings consistency, weekly report engagement, reminder usefulness, retention, and self-reported financial confidence.

Metrics should be segmented by user type and measured against a baseline established during beta testing. Budgee should not judge success by income level or absolute savings amount alone.

# 14. MVP Prioritization

The cash-outflow-first MVP should prioritize **BR-001 through BR-011, BR-014 through BR-028**, with a minimal profile and currency setup. Savings, reports, reminders, and gamification should be designed as extension points but delivered after the core engine is reliable.

The MVP must answer five questions:

1. What must I pay?
2. When must I pay it?
3. How much can I afford to allocate?
4. What can I safely spend?
5. Am I at risk of a shortage before my next income?

