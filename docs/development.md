# Development

## Prerequisites

.NET SDK 10.0.401 (see `global.json`), Flutter 3.47.7 / Dart 3.13.5, Docker for PostgreSQL tests, Git, and platform tools for native builds. Android needs a compatible JDK 17–25 and SDK; iOS needs Xcode/CocoaPods and signing for device builds. This repository does not include SDK downloads or generated build artifacts.

Install .NET from the [official download](https://dotnet.microsoft.com/download/dotnet/10.0) and Flutter from the [SDK archive](https://docs.flutter.dev/install/archive). Add their executable directories to `PATH`; `dotnet --version`, `flutter --version`, and `dart --version` should report the versions above. `docker info` must succeed. Flutter's bundled Dart belongs on the same path; do not substitute an unrelated Dart install. SDK caches and local machine settings are ignored and are not setup prerequisites committed to Git.

## Reproduce the automated checks

For this validation change, clone the source branch and enter the repository:

```sh
git clone --branch feat/validate-foundation https://github.com/TechCoeur/Budgee.git
cd Budgee
```

GitHub authentication must permit access to this repository; use its SSH clone URL if that is your configured credential method. The validation branch extends foundation baseline `af1ecc5` on `feat/mvp-foundation`. Update the branch name after this change is integrated. See [validation](validation.md#repository-and-contract-baseline) for the inspected branch baseline.

From the repository root:

```sh
bash scripts/validate-foundation.sh
# Or run one part:
bash scripts/validate-foundation.sh backend
bash scripts/validate-foundation.sh mobile
```

The script stops on the first failure. It needs no Supabase account, live database, runtime secret, or mobile configuration. Backend tests use disposable PostgreSQL; mobile tests mock provider/HTTP state. Backend test results and the reviewable migration script are written under ignored `artifacts/`. Mobile-only validation does not require Docker or .NET. Bash is required (use Git Bash/WSL on Windows with a reachable Docker daemon).

Equivalent individual commands:

```sh
dotnet restore Budgee.slnx --locked-mode
dotnet build Budgee.slnx --no-restore --configuration Release
dotnet test Budgee.slnx --no-build --configuration Release
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project backend/Budgee.Infrastructure --configuration Release --no-build
mkdir -p artifacts
dotnet ef migrations script --idempotent --project backend/Budgee.Infrastructure --configuration Release --no-build --output artifacts/migration-review.sql
cd mobile/budgee_app
flutter pub get --enforce-lockfile
dart format --output=none --set-exit-if-changed lib test
flutter analyze --no-pub
flutter test --no-pub
```

Backend tests start disposable PostgreSQL containers and apply actual EF migrations. They require Docker. JWT tests use temporary test RSA keys and the real bearer handler, not a fake identity header. API tests connect as the restricted runtime role. No live Supabase credentials are used. Flutter tests use sample records and mocked HTTP.

## Container and migration smoke check

After backend validation, from the repository root:

```sh
docker build -f deploy/Dockerfile -t budgee-api:foundation-validation .
bash scripts/smoke-container.sh
```

An optional first argument selects an already built image. The smoke script uses Docker, .NET/EF tooling, Bash and curl. It creates an isolated network and PostgreSQL 17 container, runs the actual role bootstrap SQL, and starts the image with a restricted test-only role on a random loopback port. It checks live=200, ready=503 before migrations, protected API=401, and non-root runtime UID; applies the generated SQL twice and checks ready=200 after each application. It removes only its own containers/network on exit. It never reads `.env`, uses live credentials, or connects to an existing database. This checks container/migration behavior without contacting Supabase Auth.

GitHub CI also runs migration drift detection and this smoke check. These automated checks do not replace device/provider testing or Render staging verification.

## API configuration

Use .NET development user secrets or shell environment variables. `.env.example` is a reference only; the app does not automatically load `.env`.

```sh
dotnet user-secrets set 'Supabase:Url' 'https://YOUR_PROJECT.supabase.co' --project backend/Budgee.Api
dotnet user-secrets set 'ConnectionStrings:Budgee' 'YOUR_LOCAL_OR_SUPABASE_RUNTIME_CONNECTION' --project backend/Budgee.Api
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5080 dotnet run --project backend/Budgee.Api
```

Use a restricted `budgee_api` PostgreSQL role. For Supabase provisioning and local DB migration instructions see [deployment](deployment.md). Missing identity/database config fails startup; unauthenticated requests cannot access financial routes. API contains no seed user or development auth bypass.

## Mobile configuration

Copy `mobile/budgee_app/config/example.json` to ignored `config/local.json`. Only the API URL, Supabase URL and **publishable** key belong here. Never put database credentials, a secret/service-role key, JWT signing keys or Firebase admin credentials in the app.

```sh
cd mobile/budgee_app
flutter run --dart-define-from-file=config/local.json
```

For Android emulator debug builds, API origin can be `http://10.0.2.2:5080`. Use HTTPS for iOS/devices and every release build. Native Android/iOS are the targets; no web token storage is enabled. Missing config shows a branded setup-pending screen.

Configure Supabase email/password authentication with confirmed email, a minimum 12-character password and abuse controls. Signup tells users to confirm their email then log in; deep-link auto-login and password recovery are future work. JWT validation requires Supabase asymmetric signing keys. The Figma demo is not connected to bank accounts or used as real financial data.

## Native secure storage

Android release disables backups and cleartext traffic and requires API 23+. iOS Keychain entitlements are included for each build configuration. Verify Keychain behavior on simulator/device and set the final bundle ID/signing team before distribution. Review [plugin setup](https://pub.dev/packages/flutter_secure_storage) when changing platform settings.

## Useful commands

```sh
dotnet tool restore
dotnet ef migrations add DESCRIPTIVE_NAME --project backend/Budgee.Infrastructure --output-dir Persistence/Migrations
mkdir -p artifacts
dotnet ef migrations script --idempotent --project backend/Budgee.Infrastructure --output artifacts/migration-review.sql
```

Runtime does not migrate on startup. Never use runtime credentials as schema-owner migration credentials. Do not drop or recreate an existing Supabase/public schema.

## Native build verification

Run `flutter doctor -v`, resolve platform toolchain errors, and then run from `mobile/budgee_app`:

```sh
flutter build apk --debug
flutter build ios --simulator --debug
```

The iOS command requires macOS with a compatible installed simulator runtime. A missing simulator destination or CocoaPods/Ruby problem is a toolchain blocker; it is not proof of an app build pass. These builds do not validate release signing or secure-storage behavior. Run the configured app on a device/simulator to verify signup/email confirmation, session persistence/refresh, tenant changes and retry keys. See [validation](validation.md) for actual results.
