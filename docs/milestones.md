# Milestones (BG-38)

Private, supportive acknowledgements of sustainable money habits, earned only from verified records. They count actions, never income or amounts. There are no rankings, leaderboards or streaks.

## What counts

| Milestone | Earned when | Key |
|---|---|---|
| Bills paid on time (1, 5, 10, 25, 50) | An essential, debt-minimum or other expense obligation is fully paid and its last effective payment is on or before the due date. Additional (optional) debt repayments do not count. | `on_time_payments:N` |
| Debt paid off | A debt's recorded balance is zero and at least one effective payment was made on it. | `debt_cleared:{debtId}` |
| Savings contributions (1, 5, 10, 25) | Contributions not fully corrected. | `savings_contributions:N` |
| Savings goal reached | A non-archived goal's net contributions reach its target. | `savings_goal_reached:{goalId}` |

An effective payment is one not fully reversed or refunded.

## Safety rules

- **Nothing new while something is short.** If the 30-day forecast has any shortage, evaluation awards nothing and `GET /milestones` returns `paused: true` with a supportive reason. The shortage stays visible in the plan. Once the plan is covered, the verified actions are acknowledged. This means a large optional repayment that leaves a bill unfunded is never rewarded.
- **Corrections.** If a payment or contribution is reversed, the related milestone is withdrawn quietly (`WithdrawnAt`) and progress drops to match. No message, no penalty. If the action is re-earned, the same row is restored, so there are never duplicates.
- **Opt-out.** `PUT /milestone-settings {"enabled": false}` stops new awards and hides earned ones. Progress counts still show. Turning it back on awards what the records support.

## Storage

Migration `20261205120000_BG38Milestones` adds:

- `budgee.milestones` (`Code`, `DedupKey` unique per user, `SubjectId`, `EarnedOn`, `CreatedAt`, `WithdrawnAt`). Only ids, codes and dates; titles and names are built when read.
- `budgee.milestone_settings` (`Enabled`, `UpdatedAt`, one per user).

Both have forced row-level security with the standard `tenant_isolation` policy and `SELECT, INSERT, UPDATE` for `budgee_api` (no `DELETE`). `finish_account_deletion` removes both, and `/me/export` includes both.

## Staging rollout

Run `database/releases/2026-12-05-bg38-milestones-staging.sql` once as the schema owner in the Supabase SQL Editor, then deploy the API. Its preflight stops with no changes unless `20261205110000_BG34InAppReminders` is the latest applied migration and neither table exists; the whole script is one transaction and verifies RLS, policies and the deletion function before committing. Checked locally against PostgreSQL 17 migrated to BG-34: applies cleanly, and a second run is refused by the preflight.

## Evaluation

The app calls `POST /milestones/evaluate` when the Milestones screen opens (Finance → Milestones, next to Weekly reports). It goes through the normal Idempotency-Key receipt, and the unique `(UserId, DedupKey)` index makes reruns safe. A scheduled evaluation is not added in this ticket.

## Tests

`backend/Budgee.Tests/MilestoneTests.cs`: one acknowledgement across same-key retries and fresh reruns (Gherkin 1), shortage pauses awards and the shortage stays in the plan, then awards follow once covered (Gherkin 2), reversal withdraws and re-payment restores without a duplicate row (Gherkin 3), late payments do not count, opt-out, tenant isolation, amount-free and non-judgemental wording. `AccountDeletionTests` checks both tables are emptied. `mobile/budgee_app/test/milestones_test.dart` covers the screen.
