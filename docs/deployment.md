# Supabase and Render deployment

BG-9 targets the existing **Staging-Budgee** project (`fnnuwjviishndhkpuhyq`) in TechCoeur2, Sydney (`ap-southeast-2`). Treat it as the named development environment, independently of Supabase's default `main / PRODUCTION` label. No Render service or paid plan is provisioned by this ticket. See [BG-9 evidence](bg-9-validation.md) for actual results and operational boundaries.

## Supabase

1. Enable email/password authentication, email confirmation, a minimum 12-character password and appropriate abuse controls. Configure SMTP/confirmation redirect destinations for the development environment.
2. Use an asymmetric ES256 or RS256 signing key. The API validates public JWKS at `https://YOUR_PROJECT.supabase.co/auth/v1/.well-known/jwks.json`; legacy HS256 projects must migrate signing keys before use. Verify issuer and authenticated audience with a real user session.
3. With a separate schema-owner/admin connection, review and run `database/bootstrap-role.sql`. Set a strong password for `budgee_api` using your protected administrative workflow. Do not store it in SQL source, mobile config or Git.
4. Apply the reviewed EF migrations with the **schema-owner** credential. The private `budgee` schema does not modify `auth.users`, `public`, existing policies or project data. Migration `TenantIsolation` enables FORCE RLS and grants the existing runtime role only required operations.
5. Use a direct connection or **session pooler on port 5432** for the long-lived API. Transaction pooling on port 6543 is incompatible with this implementation's session tenant context. Runtime username is `budgee_api` on direct connections; use the project-specific username format shown by Supabase for custom-role session pooling.
6. Keep `budgee` out of exposed Data API schemas. Mobile accesses Supabase Auth only. Never use `postgres`, `service_role`, a superuser, a schema-owner or a BYPASSRLS role as the runtime user.

Prepare an offline, reviewable script from the current checkout:

```sh
bash scripts/prepare-development-migrations.sh
# Review artifacts/development-migration-review.sql and its SHA-256 file.
```

The preparation script contacts no database. It packages the read-only preflight, restricted-role bootstrap, existing EF migrations, runtime grants and privilege audit in one transaction with bounded lock/statement waits and an advisory deployment lock. It contains no password. A failed check rolls back the complete transaction. Review the target project and migration hash before applying the artifact through the connected provider or an owner-only session. Never run `supabase db reset`, recreate `public`/`auth`, or use runtime credentials to migrate. EF history is now `budgee.__EFMigrationsHistory`, outside exposed Data API schemas.

If an older foundation checkout already migrated the database, preflight stops on Budgee history in `public.__EFMigrationsHistory` or Budgee tables without private history. Reconcile that history under owner review before applying; do not delete history or replay initial migrations over existing tables. If public history is shared with another app, preserve its entries and relocate only verified Budgee records. This exceptional repair is deliberately not automated. Databases already using private history can reapply the artifact safely.

If migrations ran before the runtime role existed, `database/grant-runtime.sql` restores only required grants. Bootstrap refuses an existing elevated/member/owner runtime role rather than silently changing it. `database/verify-runtime.sql` checks attributes, ownership, schema/table grants, immutable tables, FORCE RLS and owner-only history. Do not disable RLS to resolve access errors. No runtime startup migration or EnsureCreated is used.

All remote development and production runtime/owner connections must use `SSL Mode=VerifyFull`. Provide the Supabase root certificate when required and verify hostname trust. `Require` encrypts traffic but does not verify server identity. Startup rejects transaction port 6543, reset-disabled pooling, multiplexing, and usernames other than `budgee_api` / `budgee_api.<project-ref>`. Catalog checks independently verify actual role privileges. Loopback connections may use disposable local PostgreSQL without TLS; `Testing` also permits isolated Docker endpoints without TLS for automated tests. Never deploy `Testing` to a provider or Render. Opening each connection sets tenant context from the authenticated subject; default Npgsql pooling resets it on return.

## Development credentials and rotation

BG-11 adds a read-only database audit on every runtime connection checkout. Readiness becomes 503 and financial requests return sanitized 500 if the server's actual `budgee_api` role has elevated privileges, memberships or ownership, unsafe table/column grants, exposed migration history, or altered/missing FORCE RLS and tenant policies. The role name in a connection string is insufficient evidence. Use `database/verify-runtime.sql` under the owner workflow to diagnose and review repairs; do not relax the runtime check or grant broad privileges. Supported policy definitions are the existing PostgreSQL 17 migrations. No new schema migration is required by BG-11. Each checkout adds a catalog audit query; assess its latency against the hosted session pooler before release. Since Dec 2026 the API checks out one connection per `/api/v1` request and, in a single round trip, runs the audit (raising an error if it fails, so nothing after it runs), sets the tenant and reads the second factor, deletion and privacy consent gates (`SessionSecurityService.OpenRequestConnection`). `/plans/current` and `/plans/paydays` read all their records in one more round trip (`BudgetStore.PlanSnapshot`, one statement, so no transaction). The API keeps 2 pooled connections open with a 60 s keepalive unless the connection string sets `Minimum Pool Size` or `Keepalive`. `RequestRoundTripTests` and `PlanSnapshotTests` guard this. The staging database (Supabase ap-southeast-2, Sydney) is about 90-100 ms from the Render API (Singapore), so each extra round trip costs that much.

Use `https://fnnuwjviishndhkpuhyq.supabase.co` as backend `Supabase__Url` and mobile `SUPABASE_URL`. Keep owner and runtime credentials in the approved password/secret manager and inject them only into the process or owner session that needs them. Local .NET user secrets are outside Git but not encrypted; use a managed secret store for shared/hosted environments. Do not paste credentials into chat, shell commands, SQL snippets, logs, generated artifacts or Flutter defines. Enter the runtime password through a protected administrative workflow; the migration artifact never generates it. On this development host, run `bash scripts/set-development-runtime-password.sh` in your own terminal. It asks for the existing owner password and then the new `budgee_api` password twice, using psql’s hidden prompts and client-side password hashing. Do not reset the project owner password just to configure the runtime role. Once it is set, run `python3 scripts/run-development-api.py` in your terminal and enter only the new runtime password. The helper checks restricted-role TLS authentication/wrong-password rejection and API readiness, and keeps the API running on local port 5080. Passwords stay in process memory/environment, not argv, saved config, SQL snippets or Git; restart requires another protected prompt. It writes only secret-free status evidence under `artifacts/`.

The session pooler on this host requires the dashboard-provided public CA with VerifyFull. It is committed at `database/certificates/supabase-prod-ca-2021.crt` and packaged at `/app/certificates/supabase-prod-ca-2021.crt` in Docker. For local .NET set `Root Certificate` to its absolute checkout path. Its README records the official download URL, fingerprint and expiry. Database SSL enforcement is enabled; never substitute Require or disable certificate validation to bypass a trust failure.

Obtain exact endpoints from **Connect**. Direct: `db.fnnuwjviishndhkpuhyq.supabase.co:5432`, runtime username `budgee_api`; check IPv6 reachability. Session pooler: use the dashboard's exact host on port 5432, runtime username `budgee_api.fnnuwjviishndhkpuhyq`; do not infer the host from the region. Npgsql uses semicolon-separated fields; escape credential values with its connection-string builder instead of URI interpolation. Resolve certificate/network failures without weakening TLS validation.

Rotate the runtime password through the approved owner workflow, update its secret-store version, restart the API to discard old pooled connections, and verify a fresh connection using a disposable confirmed session. Confirm the previous password is rejected on a fresh connection. Password changes do not terminate already-open PostgreSQL sessions; schedule a brief maintenance window for immediate revocation. Rotate the owner password separately in Supabase and update its secret-manager entry. Owner credentials never belong in Render runtime configuration.

For signing-key rotation, prepare an asymmetric standby key, rotate using Supabase's documented overlap/cache process, verify new sessions through JWKS, and revoke the previous key after outstanding tokens/caches expire. Never export private signing keys into the API/app. Publishable-key rotation requires updating the ignored mobile config and rebuilding. Secret/service-role keys are unnecessary for Budgee's financial API.

## Provider acceptance checks

With the local API running, `python3 scripts/verify-development-sessions.py` performs the real-provider session checks using two initially empty disposable confirmed accounts and hidden password prompts. Test account addresses are optional ignored local input; credentials/tokens are never written to its report. The script checks server readiness before asking for app-user passwords. Use the app-user passwords created under Authentication > Users, separately from dashboard and database credentials. The script deliberately leaves synthetic fixtures for review and will refuse accounts with existing financial records; use fresh disposable users for a full repeat run.

For provisioning verification, record the actual migration hash/owner execution result, confirm `budgee` is absent from exposed Data API schemas, and run the role audit. Start the API with the restricted connection and verified TLS; require ready=200. Use two disposable email-confirmed sessions to verify own-wallet persistence, cross-user read/write denial and real ES256/RS256 tokens. Check expiry, wrong issuer/audience/signature, legacy HS256 rejection, wrong database passwords and invalid certificate/hostname rejection. For a later live credential-rotation drill, verify a fresh connection and rejection of the previous password. BG-9 requires the rotation runbook; its initial password provisioning and fresh runtime connection are verified separately. Preserve existing financial records.

Mobile receives only `API_BASE_URL`, `SUPABASE_URL` and `SUPABASE_PUBLISHABLE_KEY` (`sb_publishable_...`). Inspect ignored build config and built APK/app assets as well as repository history before claiming configured-mobile secret separation. Confirmation requires working email delivery; default Supabase SMTP has provider restrictions, so use approved SMTP if the test mailbox cannot receive mail. Site/redirect URLs and recovery/deep-link flows belong with BG-10; do not disable confirmation to work around delivery.

## Render

`render.yaml` defines a Docker staging web service (`budgee-api-staging`) in Singapore with port 8080, `/health/ready`, automatic deployment off, and `ASPNETCORE_ENVIRONMENT=Staging`. The `starter` plan is a **paid plan**; choose a plan and region intentionally before applying. No service has been created or deployed by this change.

Configure secret values in Render, without committing them:

| Variable | Value |
|---|---|
| `Supabase__Url` | Your project HTTPS origin |
| `ConnectionStrings__Budgee` | Restricted runtime direct/session-pooler connection; TLS certificate verification enabled |
| `AllowedHosts` | Actual `YOUR_SERVICE.onrender.com` host and any approved custom host, separated by semicolons |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ASPNETCORE_HTTP_PORTS` | `8080` |
| `Mail__Provider` | `gmail` (Gmail API over HTTPS, needed on Render's free plan, which blocks SMTP) or `smtp` |
| `Gmail__ClientId`, `Gmail__ClientSecret`, `Gmail__RefreshToken`, `Gmail__From` | From the one-time Google setup in `docs/security-login.md` |
| `Smtp__Host`, `Smtp__Port`, `Smtp__Username`, `Smtp__Password`, `Smtp__From` | Only when `Mail__Provider` is `smtp` |
| `Cors__ExtraOrigins` | Staging only: the staging PWA origin(s), e.g. `https://develop.budgee-1be.pages.dev`. Leave unset in production. |
| `Ai__AnthropicApiKey` | Optional (BG-57). Anthropic API key for AI commentary on debt reports. Unset keeps the feature hidden. `Ai__Model` overrides the default `claude-opus-5-5`. |

The Docker runtime runs as the built-in non-root .NET app user. Render terminates public HTTPS; the container listens on internal HTTP. The API allows browser requests only from the production PWA origin `https://budgeeapp.techcoeur.com` (custom domain on Cloudflare Pages) and, during the move, the original Pages address `https://budgee-1be.pages.dev`; update the `BudgeePwa` CORS policy if the production origin changes. A staging API adds its own PWA address with `Cors__ExtraOrigins` (see [environments](environments.md)). No CORS exception is needed for native mobile clients. Keep the API behind Render's TLS ingress; do not expose internal HTTP elsewhere.

Apply reviewed migrations separately before starting the runtime. Keep migration-owner credentials out of Render runtime configuration. Do not give the application schema-changing privileges.

```sh
docker build -f deploy/Dockerfile -t budgee-api:local .
# Supply your ignored backend environment file:
docker run --rm --env-file .env -p 8080:8080 budgee-api:local
```

Before beta: confirm live/ready health, real signup/token refresh, cross-user denial, duplicate confirmation retries, sanitized logging, backups/restore, export/deletion, rate limits, rollback and native secure-storage behavior. Container/automated tests do not prove live Supabase, Render or device configuration.

### Staging operations and recovery targets (proposed before-beta baseline)

The API now emits privacy-safe structured completion records containing the route template, HTTP status, elapsed milliseconds, and request ID. Business failures add a stable error code; readiness failures retain exception type and PostgreSQL SQLSTATE. Do not enable framework SQL/JWT diagnostics or log request bodies, query values, tokens, balances, names, or raw path IDs. Configure log-based alerts in the staging observability provider and verify payload redaction before adding recipients.

Use these measurable initial objectives for rehearsal; review them against measured staging load before beta:

| Signal | Initial target / alert |
|---|---|
| API request latency | p95 under 1 second over 5 minutes; alert when over target for 10 minutes |
| Server errors | alert when HTTP 5xx exceeds 2% of requests over 5 minutes (minimum 20 requests) |
| Forecast failures | alert on any repeated `GET /api/v1/plans/current` business or server failure; group by stable code and route |
| Mutation failures | alert when 5xx mutation requests exceed 1% over 5 minutes (minimum 10 writes); distinguish expected 4xx conflicts/validation |
| Readiness | alert after two consecutive `/health/ready` failures; `/health/live` is process-only and is not a database signal |
| Recovery point objective | maximum 24 hours of data loss for the pre-beta backup plan |
| Recovery time objective | restore service and validate a synthetic account within 4 hours |

Before beta, record the actual Render metrics/log alert setup, observed latency, backup schedule/retention, restore timestamp, recovered migration version, measured RPO/RTO, and rollback image/version in the release record. These targets are not evidence that a live service, backup, or alert has been configured.

### Staging recovery rehearsal

1. Confirm the staging project/host and secret values, check `/health/live` and `/health/ready`, and record the deployed image and private schema migration version.
2. Use only a disposable staging database and synthetic account. Take a provider-supported backup or snapshot and record its timestamp; never copy production financial records into the rehearsal.
3. Rehearse a failed API release using the prior known-good image. Do not run migrations automatically. Verify rollback health and an authenticated synthetic plan.
4. Restore the snapshot into an isolated staging database, apply only the reviewed migration recovery procedure, and verify wallet, income, obligation, receipt, and audit consistency with synthetic fixtures.
5. Record start/end UTC instants, backup age, recovered version, observed data loss, and whether RPO/RTO targets passed. Keep credentials and financial values out of the evidence.

No live staging deploy, backup, restore, rotation, or migration was performed by this change. A human operator must run and record these provider actions before BG-14 can be completed.

For a repeatable local image check without live credentials, run `bash scripts/smoke-container.sh IMAGE_NAME` after the Release backend build. It checks the actual role bootstrap, migration SQL application/reapplication, readiness before/after migrations, authentication boundary and non-root UID against a disposable database. See [development](development.md#container-and-migration-smoke-check).

## Future background work

No FCM credentials, reminder cron job or financial batch worker is included. Add a durable, idempotent scheduler after recurring horizon maintenance and notification preferences exist. Default push text must conceal amounts and debt names.

Sources: [Npgsql process password configuration](https://www.npgsql.org/doc/connection-string-parameters.html), [Supabase database connections](https://supabase.com/docs/guides/database/connecting-to-postgres), [Supabase signing keys](https://supabase.com/docs/guides/auth/signing-keys), [Supabase SSL enforcement](https://supabase.com/docs/guides/platform/ssl-enforcement), [Npgsql TLS verification](https://www.npgsql.org/doc/security.html), [Render blueprint specification](https://render.com/docs/blueprint-spec).
