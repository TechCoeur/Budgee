# Foundation validation

Revalidated locally on October 10, 2026 (Asia/Manila), from an isolated source checkout. No production database, Supabase project or Render service was configured, migrated or deployed.

## Repository and contract baseline

The working foundation inspected was `feat/mvp-foundation` at `af1ecc5`; validation changes are on `feat/validate-foundation`. At inspection, remote `main` was `ba24655`, with 5,615 tracked paths consisting of SDK/build/generated files and a short README; it lacked the source solution, project files and foundation docs. A clone of that `main` is not a reproducible application checkout. This ticket preserves the existing source foundation and leaves branch integration and cleanup of generated files on `main` for review; it does not merge, rewrite history or delete those files. Recheck this baseline after integration.

Inspected README, architecture, requirements coverage, setup/deployment/API notes, BRD/spec v1.0, design palette, Figma thumbnail/page flow, project manifests, authentication/persistence/financial modules, mobile startup/session/API code and tests before editing. SDKs were available locally but not on the default PATH; validation explicitly selected .NET SDK 10.0.401/runtime 10.0.12 and Flutter 3.47.7/Dart 3.13.5. Generated application build files were absent at the start of the isolated checkout. Docker Desktop reported 28.4.0; test databases use `postgres:17-alpine`.

The request did not supply ticket-specific Requirements/Gherkin sections, and no such scenarios were found in the checked-in references. The stated scope, “Validate and document the existing monorepo foundation,” was used to bound this work. Additional scenario acceptance remains pending; these checks do not establish that the entire BRD/MVP is complete.

## Changes

- Added `scripts/validate-foundation.sh` with locked restores, Release build/tests, migration model-drift/script generation and Flutter formatting/analysis/tests; it supports backend/mobile-only runs.
- Added `scripts/smoke-container.sh` to verify the actual role bootstrap, restricted runtime connection, image health/authentication/non-root behavior and repeated application of generated migration SQL on disposable PostgreSQL.
- Added CI migration-drift and container smoke steps; documented SDK/PATH requirements, platform checks and aligned setup commands with CI.
- Added seven backend cases for startup configuration, anonymous health/response headers, session-derived ownership/preferences and migration reapplication preserving financial records/audit/retry receipts. Added a signed-out startup widget case that verifies no wallet access before login.

Application modules, money/date rules, API payloads, schemas/migrations, lockfiles and reference/design assets are unchanged. No user data or secrets were added to Git.

## Executed checks and actual results

| Check | Result |
|---|---|
| `bash scripts/validate-foundation.sh` | Passed end-to-end after formatting the new widget case; no skipped stages |
| `dotnet restore Budgee.slnx --locked-mode` | Passed for all five projects |
| `dotnet build Budgee.slnx --no-restore --configuration Release` | Passed; 0 warnings, 0 errors |
| `dotnet test Budgee.slnx --no-build --configuration Release` | 35 passed, 0 failed, 0 skipped; real PostgreSQL migrations/RLS, JWT handler, concurrent idempotency and domain rules |
| `dotnet tool restore` | Restored pinned `dotnet-ef` 10.0.12 |
| `dotnet ef migrations list --project backend/Budgee.Infrastructure --no-connect` | Both existing migrations listed; database applied status intentionally unavailable without a connection |
| `dotnet ef migrations has-pending-model-changes --project backend/Budgee.Infrastructure --configuration Release --no-build` | No model changes since the last migration |
| `dotnet ef migrations script --idempotent --project backend/Budgee.Infrastructure --configuration Release --no-build --output artifacts/migration-review.sql` | Generated successfully |
| `flutter pub get --enforce-lockfile` | Passed without lockfile changes; newer incompatible package versions were reported, not adopted |
| `dart format --output=none --set-exit-if-changed lib test` | Passed; 20 files, 0 changes after formatting the new widget case |
| `flutter analyze --no-pub` | No issues |
| `flutter test --no-pub --reporter expanded` | 10 passed; sample/provider/HTTP fixtures, no real account |
| `docker build -f deploy/Dockerfile -t budgee-api:foundation-validation .` | Passed |
| `bash scripts/smoke-container.sh` | Live 200, unmigrated ready 503, protected `/api/v1/me` 401, UID 1654; ready 200 after first and second SQL application. Own containers/network cleaned up |
| `bash -n scripts/validate-foundation.sh scripts/smoke-container.sh` and `git diff --check` | Passed |
| `flutter doctor -v` | Reported missing Android SDK, unavailable iOS simulator runtime and nonworking CocoaPods/Ruby setup |
| `flutter build apk --debug --no-pub` | Failed: no Android SDK found |
| `flutter build ios --simulator --debug --no-pub` | Failed: no Xcode build settings/destination found |
| `xcodebuild -showBuildSettings -project ios/Runner.xcodeproj -scheme Runner -sdk iphonesimulator` | Failed: no destinations for Runner/build; native build remains unverified |

Backend results are saved to ignored `artifacts/test-results/foundation.trx`; generated SQL and application logs are under `artifacts/`. The [development guide](development.md) gives the commands to reproduce checks. The validation script stops on any failed stage and does not silently skip database tests.

## Remaining limitations

Android/iOS binaries and platform secure-storage behavior are not validated. Resolve the Android SDK and Xcode simulator/CocoaPods environment before rerunning native builds; a widget pass is not a device pass. Real Supabase email confirmation, sign-in, refresh/JWKS rotation, session-pooler/TLS configuration and Render staging still need verification. Release signing, backups/restore, rollback and broader product flows remain as recorded in [requirements coverage](requirements-coverage.md).

GitHub SSH repository access was verified. The optional GitHub app connection requires the user's authentication; no connector connection or remote CI success is claimed here. Updated CI has been prepared, but local results do not establish a remote run, store build or deployment. Missing ticket-specific scenarios and the `main` integration gap prevent treating this report as full ticket/MVP acceptance.

To regenerate a sample dashboard image with the real bundled font:

```sh
cd mobile/budgee_app
BUDGEE_PREVIEW_PATH="$PWD/../../artifacts/budgee-home.png" flutter test test/widget_test.dart --plain-name 'dashboard separates confirmed cash, spendable cash and expected income'
```

The image uses test fixtures, not a connected financial account. Generated artifacts are ignored by Git.
