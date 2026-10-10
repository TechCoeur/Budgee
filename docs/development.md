# Development

## Prerequisites

.NET SDK 10.0.401 (see `global.json`), Flutter 3.47.7 / Dart 3.13.5, Docker for PostgreSQL tests, Git, and platform tools for native builds. Android needs a compatible JDK 17–25 and SDK; iOS needs Xcode/CocoaPods and signing for device builds. This repository does not include SDK downloads or generated build artifacts.

```sh
dotnet restore Budgee.slnx --locked-mode
dotnet build Budgee.slnx --no-restore
dotnet test Budgee.slnx --no-restore
cd mobile/budgee_app
flutter pub get --enforce-lockfile
flutter analyze
flutter test
```

Backend tests start disposable PostgreSQL containers and apply actual EF migrations. They require Docker. JWT tests use temporary test RSA keys and the real bearer handler, not a fake identity header. API tests connect as the restricted runtime role. No live Supabase credentials are used. Flutter tests use sample records and mocked HTTP.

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
dotnet ef migrations script --idempotent --project backend/Budgee.Infrastructure --output migration-review.sql
```

Runtime does not migrate on startup. Never use runtime credentials as schema-owner migration credentials. Do not drop or recreate an existing Supabase/public schema.
