# BG-9 development Supabase evidence

Date: October 14, 2026 (Asia/Manila). Source baseline: `42d7055` on `feat/fix-native-builds`; changes are isolated on `feat/bg-9-supabase-development`.

## Named provider environment

The user supplied [Staging-Budgee](https://supabase.com/dashboard/project/fnnuwjviishndhkpuhyq), in TechCoeur2, Free, Sydney (`ap-southeast-2`). The dashboard reported Healthy and linked TechCoeur/Budgee. Its default `main / PRODUCTION` label is a provider branch label; the user designated this project for BG-9 development. No other projects, plans or services were changed.

Verified through the authenticated dashboard: email provider enabled, email confirmation enabled, anonymous sign-in disabled. Minimum password length was raised from 6 to 12, saved and reopened to verify persistence. The public HTTPS JWKS endpoint returned an ES256 P-256 key, key ID `6b26d588-55f4-4849-bd0b-ad0f31973d85`. This proves discovery/public key availability, not a successful real-user sign-in.

A read-only SQL preflight ran as `postgres`: database `postgres`; Budgee schema absent; public/private EF history absent; `budgee_api` absent; auth users 0; public tables 0. It did not read financial records or change database objects. Provider/system schemas are preserved.

Connect panel endpoints: direct `db.fnnuwjviishndhkpuhyq.supabase.co:5432`; session pooler `aws-0-ap-southeast-2.pooler.supabase.com:5432`. Direct uses IPv6 by default; the session pooler is the IPv4 alternative. Runtime uses custom role `budgee_api` / `budgee_api.fnnuwjviishndhkpuhyq`, respectively. Neither endpoint has yet been authenticated using the restricted role.

## Repository changes and checks

The existing migrations and source BRD/spec/Figma remain unchanged. EF migration history now lives in `budgee`, and preflight stops on legacy/untracked schemas instead of replaying migrations. Bootstrap refuses unsafe existing roles. The packaged artifact applies preflight/bootstrap/migrations/grants/audit in one bounded transaction. Remote runtime/owner connection validation enforces VerifyFull TLS and rejects transaction pooling, disabled session resets and multiplexing. Runtime username validation excludes owner/service roles; database audit verifies actual role privileges.

| Check | Result | Evidence and boundary |
|---|---|---|
| Locked restore / Release build | PASS | 0 warnings/errors; `artifacts/bg9-backend.log` |
| Backend regression tests | PASS | 56/56; `artifacts/test-results/foundation.trx`; PostgreSQL 17, local RSA/ES256 keys |
| Latest bootstrap/audit recheck | PASS | 2/2 provisioning tests after final SQL ownership checks; `bg9-provisioning.trx` |
| Migration model drift | PASS | No pending model changes; existing migration source untouched |
| Exact packaged migration artifact | PASS locally | SHA-256 `139d79cd8891b121e083975c81d2e0b411bda8dfa4f5724456fdb4131d051d20`; applied twice by the container smoke check |
| Container startup / migration readiness | PASS | live=200; ready=503 before / 200 after both applications; protected endpoint=401; non-root UID 1654 |
| Grants / FORCE RLS / preservation | PASS locally | All seven tables audited; no-tenant reads empty; owner-only history; schema changes/deletes/immutable updates denied; provider and wallet sentinels survive reapplication |
| Negative credentials / unsafe roles | PASS locally | Incorrect password rejected with 28P01; unsafe BYPASSRLS role causes bootstrap/audit failure without silently changing it |
| Connection configuration | PASS locally | Remote Development/Production reject unverified TLS without logging credentials; transaction pooler/reset-disabled/multiplexed/owner connections rejected |
| Signing algorithms | PASS locally | ES256 registered session persists/reads its wallet; legacy HS256 and existing invalid-token cases rejected |
| Mobile config | PASS for configuration | Ignored `config/local.json` has only API origin, project origin and publishable key; Android emulator API origin `http://10.0.2.2:5080`; API is not yet connected to this provider |
| Reachable repository-history credential scan | PASS within scan limits | 1,765 text blobs; no matches for high-confidence Supabase secret/GitHub token/private-key/JWT/password-URI patterns; `artifacts/history-secret-check.json`; excludes ignored config and native binaries |

The packaged SQL artifact contains no passwords or sample financial data. Generated SQL/logs/test results live under ignored `artifacts/`. The mobile publishable key is in ignored local config, not the committed sources. No owner/runtime/password/signing/service-role credential was received or committed.

## Acceptance matrix and pending provider actions

| Gherkin scenario | Status | Remaining evidence |
|---|---|---|
| Apply migrations safely | PASS locally; PENDING on provider | Review/approve the exact artifact, apply as owner to Staging-Budgee, run the catalog audit, set restricted-role password through the protected administrative workflow, connect with verified TLS |
| Separate mobile and server secrets | PASS for source/local config; PENDING for configured build | Inspect approved secret-store injection and a configured native build; no privileged credentials in mobile assets |

BG-9 remains **In Progress**. A browser operation that creates the database login role/grants requires action-time confirmation under the computer-use rules. Setting a new authentication credential through the browser requires the user to perform its entry/submission. The Supabase CLI currently has no access token; the proposed Supabase plugin is not yet confirmed connected. These facts do not invalidate the verified dashboard/public-JWKS checks above.

After provider application, verify exposed Data API schemas exclude `budgee`, confirmed-email delivery, API readiness, real JWT/JWKS access using two disposable confirmed users, cross-user denial, wrong-password failure, invalid-certificate/hostname failure, and credential rotation on fresh connections. Local mocked-key/container evidence does not establish those live checks. Configure credentials through the approved secret manager; do not paste them into chat or the review artifact. See [deployment runbook](deployment.md).
