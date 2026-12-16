# Environments: staging (develop) and production (main)

Since 2026-12-16 Budgee has two long-lived branches:

| Branch | Environment | PWA address | API | Database |
|---|---|---|---|---|
| `main` | Production | https://budgeeapp.techcoeur.com | production Render service | Supabase **Staging-Budgee** |
| `develop` | Staging | https://develop.budgee-1be.pages.dev (optional custom domain, see below) | staging Render service | shared for now: the same Supabase project as production |

Until the staging services in the checklist below exist, both branches still use today's single setup (Supabase **Staging-Budgee**, Render API, Cloudflare Pages project `budgee-1be`).

## Branch flow

1. Start every change from `develop`: `git switch develop && git pull && git switch -c feat/short-name` (or `claude/...`).
2. Open the pull request **into `develop`**. CI (`Budgee CI`, `Native builds`, `PWA preview`) runs on it.
3. Merge into `develop`. GitHub Actions publishes the PWA to the staging address. Deploy the staging API on Render and test there.
4. To release, open a pull request **from `develop` into `main`** ("Release YYYY-MM-DD"). Merge it after staging is checked. Actions publishes the PWA to https://budgeeapp.techcoeur.com, then deploy the production API on Render and apply any new migrations to the production database.
5. Urgent production fix: branch from `main`, pull request into `main`, then merge `main` back into `develop` so they don't drift.

Database migrations go to the staging database first (after merging into develop) and to production only as part of a release.

## What the repository does

- `ci.yml`, `native-builds.yml` and `pwa-preview.yml` run on pushes to `main`, `develop` and `feat/**`, and on every pull request (into either branch).
- `pwa-preview.yml` picks the build settings with `scripts/select-pwa-environment.sh`:
  - `main`, and pull requests into `main`: repository variables `BUDGEE_API_BASE_URL`, `BUDGEE_SUPABASE_URL`, `BUDGEE_SUPABASE_PUBLISHABLE_KEY` (unchanged, production).
  - Everything else, including `develop`: `STAGING_BUDGEE_API_BASE_URL`, `STAGING_BUDGEE_SUPABASE_URL`, `STAGING_BUDGEE_SUPABASE_PUBLISHABLE_KEY` when all three are set. Until then it uses the production values and prints a warning. Setting only some of them fails the build, so staging can never mix a staging API with production sign-in.
- The Cloudflare deploy runs `wrangler pages deploy --branch=<branch>`. A push to `main` is the Pages production deployment (custom domain). A push to `develop` becomes a preview deployment with the stable alias `https://develop.budgee-1be.pages.dev`.
- The API allows browser calls from the production PWA origins. A staging API adds its own PWA address with the environment variable `Cors__ExtraOrigins` (https origins only, separated by `;`). Production leaves it unset.

## Checklist outside GitHub (manual)

Do not change the production services while doing this. Create the staging pieces next to them.

### 1. GitHub

- Branch `develop` exists (created from `main`). Optional: Settings → Branches → protect `main` and `develop` (require pull requests and passing `Budgee CI`).
- Optional: Settings → General → Default branch → `develop`, so new pull requests target it.
- After the staging services exist, Settings → Secrets and variables → Actions → **Variables** → add:
  - `STAGING_BUDGEE_API_BASE_URL` = the staging Render URL, for example `https://budgee-api-staging.onrender.com`
  - `STAGING_BUDGEE_SUPABASE_URL` and `STAGING_BUDGEE_SUPABASE_PUBLISHABLE_KEY` = the same values as `BUDGEE_SUPABASE_URL` and `BUDGEE_SUPABASE_PUBLISHABLE_KEY` while the database is shared
- Leave `BUDGEE_*` (production) and `BUDGEE_PAGES_PROJECT` as they are. Cloudflare secrets stay shared.

### 2. Supabase (shared for now)

Decision 2026-12-16: until launch, staging and production share one Supabase project, **Staging-Budgee**. No second project is created yet.

What this means:

- A user signed up on the staging site exists in production too, with the same data. Use clearly named test accounts on staging and clean them up with the project's test-data cleanup SQL.
- A migration applied for `develop` changes the database the production app uses. Only merge migrations into `develop` that the current `main` code still works with (add columns and tables; don't rename or drop until the release that stops using them), and release them to `main` soon after.

The only change needed now, in Staging-Budgee → Authentication → URL Configuration:

- Keep the Site URL `https://budgeeapp.techcoeur.com` (production).
- Add Redirect URL `https://develop.budgee-1be.pages.dev/auth-callback` (plus the staging custom domain if you add one). Keep the existing ones.

Emails sent from the staging site use the same templates. The sign-up and reset links go back to whichever site asked for them, because the app sends its own address as the redirect.

Later, when production needs its own database: create a new Supabase project, set it up as in [deployment](deployment.md) (bootstrap role, reviewed migrations, `budgee_api` password, deletion worker role, asymmetric JWT key, email templates, URL configuration), then switch the production Render variables and the `BUDGEE_SUPABASE_*` GitHub variables to it.

### 3. Render (second service)

Each environment needs its own web service from this repository (runtime Docker, health check `/health/ready`, auto-deploy off). The Dockerfile is not at the repository root, so set these under Service → Settings → Build & Deploy:

| Setting | Value |
|---|---|
| Root Directory | leave empty (repository root) |
| Dockerfile Path | `./deploy/Dockerfile` |
| Docker Build Context Directory | `.` (repository root; the Dockerfile copies `backend/` and `database/`) |
| Docker Command | leave empty |
| Health Check Path | `/health/ready` |

Without them Render looks for `./Dockerfile` and the build fails with `open Dockerfile: no such file or directory`. Deploy staging from branch `develop` and production from branch `main` (Service → Settings → Build & Deploy → Branch). Free instance hours are shared by all free services in a Render workspace, so two free services in one workspace may run out; putting production and staging in different workspaces avoids that.

Environment variables per service. While the database is shared, the Supabase and connection string values are the same on both services:

| Variable | Production | Staging |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` | `Staging` |
| `ASPNETCORE_HTTP_PORTS` | `8080` | `8080` |
| `AllowedHosts` | production service host, e.g. `budgee-des7.onrender.com` (or the new account's host) | staging service host |
| `Supabase__Url`, `Supabase__AnonKey`, `Supabase__ServiceRoleKey` | Staging-Budgee (current values) | same as production while shared |
| `ConnectionStrings__Budgee` | current value (session pooler 5432, `SSL Mode=VerifyFull`) | same as production while shared |
| `ConnectionStrings__DeletionWorker` | current value | not set while shared, so only production runs account deletion and scheduled jobs |
| `ScheduledJobs__Enabled` | not set | `false` while shared, so reminders and reports are not sent twice |
| `Mail__Provider`, `Gmail__ClientId`, `Gmail__ClientSecret`, `Gmail__RefreshToken`, `Gmail__From` | `gmail` + current values | `gmail` + same values (or a separate sender) |
| `Cors__ExtraOrigins` | not set | `https://develop.budgee-1be.pages.dev` (add the staging custom domain with `;` if you make one) |
| `Ai__AnthropicApiKey` | not set (AI card stays hidden) | not set |

When the production API moves to its new Render account, change `BUDGEE_API_BASE_URL` in GitHub to the new URL and push to `main` (or re-run the PWA workflow on `main`) so the production PWA is rebuilt with it.

### 4. Cloudflare Pages

- Pages project `budgee-1be` → Settings → Builds & deployments: production branch must be `main`.
- The staging site needs nothing else: `https://develop.budgee-1be.pages.dev` appears after the first push to `develop`.
- Optional staging custom domain (for example `budgeeapp-staging.techcoeur.com`): add it under Custom domains, then make its DNS record `CNAME budgeeapp-staging → develop.budgee-1be.pages.dev`. Add it to the staging Supabase redirects and the staging `Cors__ExtraOrigins`.
- Optional: protect staging previews with Cloudflare Access so only testers can open them.

## Checks once staging is set up

- Push to `develop`: the PWA workflow log says `staging, API https://<staging api>`.
- Open the staging address, sign up a test user: the confirmation email links back to the staging address, the login code arrives, Home loads with no CORS error.
- Production sign-in on https://budgeeapp.techcoeur.com still works.
