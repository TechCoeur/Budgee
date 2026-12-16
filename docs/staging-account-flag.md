# Staging account flag (shared database)

Staging (`develop`) and production (`main`) share one Supabase project for now. To keep test data apart, every account carries one flag in `budgee.account_environments`:

| Column | Meaning |
|---|---|
| `UserId` | the Supabase user |
| `IsStaging` | `true` when the account was first used through the staging API, `false` for production |
| `CreatedAt` | when it was stamped |

All Budgee records belong to one account, so the account flag marks all of that account's data. No other table changes.

## How the API uses it

- Setting `Deployment__IsStaging=true` on the **staging** Render service only. Production leaves it unset (`false`). Startup refuses `true` with `ASPNETCORE_ENVIRONMENT=Production`.
- On every `/api/v1` request, in the same database round trip as the existing security checks, the API stamps an account that has no flag yet with its own environment, then reads the flag. An account being deleted is never stamped again.
- `Deployment__SeparateAccounts` (default `true`): each API serves only its own accounts. A staging account on the live site, or a live account on the staging site, gets HTTP 403 `WRONG_ENVIRONMENT`, including the sign-in code step. Set it to `false` to only mark accounts without refusing any.
- The runtime role can read and add a flag but never change or delete it. Account deletion removes it.

Migration `20261216150000_AccountEnvironment` stamps every account that exists when it runs (from `auth.users`) as production.

## Order of steps (shared database, so this touches production)

1. Run `database/releases/2026-12-16-account-environment-shared-db.sql` once as the schema owner in the Supabase SQL Editor. It stops without changes unless BG-57 is the latest migration, and checks every existing account was stamped production before committing.
2. Deploy the production API (it needs the table; with no setting it stamps new accounts as production).
3. Create or deploy the staging API with `Deployment__IsStaging=true`.

## Finding and removing staging data

```sql
-- Read-only: staging accounts and their emails
SELECT e."UserId", u.email, e."CreatedAt"
FROM budgee.account_environments e JOIN auth.users u ON u.id = e."UserId"
WHERE e."IsStaging"
ORDER BY e."CreatedAt";
```

To remove a staging account and everything it saved, delete it with the app's own account deletion, or delete the user under Supabase Authentication → Users and then run the project's test-data cleanup SQL for that user. Production accounts are never matched by `"IsStaging"`.
