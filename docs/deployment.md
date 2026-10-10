# Supabase and Render deployment

This repository prepares deployment; no service, database, credential or paid plan is provisioned automatically. Begin with a separate development Supabase project and Render staging service.

## Supabase

1. Enable email/password authentication, email confirmation, a minimum 12-character password and appropriate abuse controls. Configure SMTP/confirmation redirect destinations for the development environment.
2. Use an asymmetric ES256 or RS256 signing key. The API validates public JWKS at `https://YOUR_PROJECT.supabase.co/auth/v1/.well-known/jwks.json`; legacy HS256 projects must migrate signing keys before use. Verify issuer and authenticated audience with a real user session.
3. With a separate schema-owner/admin connection, review and run `database/bootstrap-role.sql`. Set a strong password for `budgee_api` using your protected administrative workflow. Do not store it in SQL source, mobile config or Git.
4. Apply the reviewed EF migrations with the **schema-owner** credential. The private `budgee` schema does not modify `auth.users`, `public`, existing policies or project data. Migration `TenantIsolation` enables FORCE RLS and grants the existing runtime role only required operations.
5. Use a direct connection or **session pooler on port 5432** for the long-lived API. Transaction pooling on port 6543 is incompatible with this implementation's session tenant context. Runtime username is `budgee_api` on direct connections; use the project-specific username format shown by Supabase for custom-role session pooling.
6. Keep `budgee` out of exposed Data API schemas. Mobile accesses Supabase Auth only. Never use `postgres`, `service_role`, a superuser, a schema-owner or a BYPASSRLS role as the runtime user.

Generate a reviewable script or apply in the named development environment:

```sh
dotnet tool restore
mkdir -p artifacts
dotnet ef migrations script --idempotent --project backend/Budgee.Infrastructure --output artifacts/migration-review.sql
# Set BUDGEE_MIGRATION_CONNECTION securely in the current shell, then:
dotnet ef database update --project backend/Budgee.Infrastructure
```

If migrations ran before the role existed, use the grants in `TenantIsolation` to grant the newly provisioned role access after review. Do not disable RLS to resolve access errors. The design-time connection defaults to a non-secret localhost placeholder; no runtime startup migration or EnsureCreated is used.

For production, `ConnectionStrings__Budgee` must use `SSL Mode=VerifyFull`. Provide the Supabase root certificate when required by the connection/provider, and verify hostname trust. Npgsql resets pooled sessions by default; do not set `No Reset On Close=true`. Opening each connection sets tenant context from the authenticated subject with a parameterized command.

## Render

`render.yaml` defines a Docker web service in Singapore with port 8080 and `/health/ready`. The `starter` plan is a **paid plan**; choose a plan and region intentionally before applying. Automatic deployment is off while the foundation is reviewed.

Configure secret values in Render, without committing them:

| Variable | Value |
|---|---|
| `Supabase__Url` | Your project HTTPS origin |
| `ConnectionStrings__Budgee` | Restricted runtime direct/session-pooler connection; TLS certificate verification enabled |
| `AllowedHosts` | Actual `YOUR_SERVICE.onrender.com` host and any approved custom host, separated by semicolons |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ASPNETCORE_HTTP_PORTS` | `8080` |

The Docker runtime runs as the built-in non-root .NET app user. Render terminates public HTTPS; the container listens on internal HTTP. No CORS exception is needed for native mobile clients. Keep the API behind Render's TLS ingress; do not expose internal HTTP elsewhere.

Apply reviewed migrations separately before starting the runtime. Keep migration-owner credentials out of Render runtime configuration. Do not give the application schema-changing privileges.

```sh
docker build -f deploy/Dockerfile -t budgee-api:local .
# Supply your ignored backend environment file:
docker run --rm --env-file .env -p 8080:8080 budgee-api:local
```

Before beta: confirm live/ready health, real signup/token refresh, cross-user denial, duplicate confirmation retries, sanitized logging, backups/restore, export/deletion, rate limits, rollback and native secure-storage behavior. Container/automated tests do not prove live Supabase, Render or device configuration.

For a repeatable local image check without live credentials, run `bash scripts/smoke-container.sh IMAGE_NAME` after the Release backend build. It checks the actual role bootstrap, migration SQL application/reapplication, readiness before/after migrations, authentication boundary and non-root UID against a disposable database. See [development](development.md#container-and-migration-smoke-check).

## Future background work

No FCM credentials, reminder cron job or financial batch worker is included. Add a durable, idempotent scheduler after recurring horizon maintenance and notification preferences exist. Default push text must conceal amounts and debt names.

Sources: [Supabase database connections](https://supabase.com/docs/guides/database/connecting-to-postgres), [Supabase JWTs](https://supabase.com/docs/guides/auth/jwts), [Render blueprint specification](https://render.com/docs/blueprint-spec).
