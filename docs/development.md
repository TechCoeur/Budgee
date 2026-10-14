# Development

## Prerequisites

.NET SDK 10.0.401 (see `global.json`), Flutter 3.47.7 / Dart 3.13.5, Docker for PostgreSQL tests, Git, and platform tools for native builds. Android needs a compatible JDK 17–25 and SDK; iOS needs Xcode/CocoaPods and signing for device builds. This repository does not include SDK downloads or generated build artifacts.

Backend tests also use Python 3 and the PostgreSQL `psql` client to exercise the operator validation runner against disposable PostgreSQL and a real local API. Helper tests additionally use curl and OpenSSL for verified HTTPS, hostname and untrusted-CA checks. Live BG-11 validation uses these same tools. Neither the automated runner tests nor ordinary CI require Supabase credentials.

Install .NET from the [official download](https://dotnet.microsoft.com/download/dotnet/10.0) and Flutter from the [SDK archive](https://docs.flutter.dev/install/archive). Add their executable directories to `PATH`; `dotnet --version`, `flutter --version`, and `dart --version` should report the versions above. `docker info` must succeed. Flutter's bundled Dart belongs on the same path; do not substitute an unrelated Dart install. SDK caches and local machine settings are ignored and are not setup prerequisites committed to Git.

## Reproduce the automated checks

For this validation change, clone the source branch and enter the repository:

```sh
git clone --branch feat/fix-native-builds https://github.com/TechCoeur/Budgee.git
cd Budgee
```

GitHub authentication must permit access to this repository; use its SSH clone URL if that is your configured credential method. This native repair branch extends independent audit `4f21b4c`, ultimately based on foundation `af1ecc5` on `feat/mvp-foundation`. It includes the debug Android manifest fix needed for the builds below. Update the branch name after this change is integrated. See [validation](validation.md#repository-and-contract-baseline) for historical baselines and [native validation](native-toolchain-validation.md) for current build evidence.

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

An optional first argument selects an already built image. The smoke script uses Docker, .NET/EF tooling, Bash, Python 3 and curl. It creates an isolated network and PostgreSQL 17 container, runs the actual role bootstrap SQL, and starts the image with a restricted test-only role on a random loopback port. It checks live=200, ready=503 before migrations, protected API=401, and non-root runtime UID; applies the reviewed BG-9 transaction artifact twice and checks ready=200 after each application. It removes only its own containers/network on exit. It never reads `.env`, uses live credentials, or connects to an existing database. This checks the exact BG-9 migration artifact, including preflight and privilege audit, without contacting Supabase Auth. The Testing environment permits TLS-free disposable Docker connections; never use it for hosted environments.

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

Android release disables backups and cleartext traffic. The pinned Flutter SDK makes the app's effective minimum API **24** (the APK manifest confirms it). iOS Keychain entitlements are included for each build configuration. Verify Keychain behavior on simulator/device and set the final bundle ID/signing team before distribution. Review [plugin setup](https://pub.dev/packages/flutter_secure_storage) when changing platform settings.

## Useful commands

```sh
dotnet tool restore
dotnet ef migrations add DESCRIPTIVE_NAME --project backend/Budgee.Infrastructure --output-dir Persistence/Migrations
mkdir -p artifacts
dotnet ef migrations script --idempotent --project backend/Budgee.Infrastructure --output artifacts/migration-review.sql
```

Runtime does not migrate on startup. Never use runtime credentials as schema-owner migration credentials. Do not drop or recreate an existing Supabase/public schema.

## Native build verification

### macOS toolchains

Keep SDK installs outside the checkout so a clean clone can use them. For example, extract .NET SDK **10.0.401** into `~/.dotnet` and Flutter **3.47.7** into `~/Library/Developer/Budgee/flutter`. On Apple Silicon, Homebrew can provide a compatible JDK and CocoaPods without using the obsolete system Ruby installation:

```sh
brew update
brew install openjdk@21 cocoapods
export DOTNET_ROOT="$HOME/.dotnet"
export ANDROID_HOME="$HOME/Library/Android/sdk"
export JAVA_HOME="/opt/homebrew/opt/openjdk@21/libexec/openjdk.jdk/Contents/Home"
export PATH="$DOTNET_ROOT:$HOME/Library/Developer/Budgee/flutter/bin:/opt/homebrew/bin:$JAVA_HOME/bin:$ANDROID_HOME/cmdline-tools/latest/bin:$ANDROID_HOME/platform-tools:$PATH"
dotnet --version
flutter --version
java -version
pod --version
```

Adjust SDK locations and the Homebrew prefix for your machine. Save these exports in a user-owned shell configuration and source it before running non-interactive verification. `global.json` selects a version within the invoked .NET install; it does not make a separate installation discoverable. A successful `command -v dotnet` alone does not establish SDK compatibility. An old `/usr/local/bin/pod` using Intel Ruby extensions can fail on Apple Silicon; put the working Homebrew `pod` first on `PATH` instead of altering system gems.

Download the macOS package from [Android's official command-line tools](https://developer.android.com/studio#command-tools), verify its published SHA-256, and extract the `cmdline-tools` directory to `$ANDROID_HOME/cmdline-tools/latest`. With the JDK selected above:

```sh
sdkmanager --sdk_root="$ANDROID_HOME" --licenses
sdkmanager --sdk_root="$ANDROID_HOME" 'platform-tools' 'platforms;android-35' 'platforms;android-36' 'build-tools;36.0.0' 'ndk;28.2.13676358' 'cmake;3.22.1'
```

The app's compile SDK and NDK versions come from the pinned Flutter SDK; the native dependency build also requires API 35 and CMake 3.22.1. The first builds installed them automatically; preinstalling them makes those prerequisites explicit. Use this project's Gradle wrapper rather than installing or upgrading Gradle separately. No Android Studio or emulator is needed to build a debug APK. Review and accept the SDK licenses for your own development environment.

For iOS, select the full Xcode developer directory, complete its first-launch setup if required, and install its matching simulator runtime. Check the required version with `flutter doctor -v` and `xcodebuild -showsdks`. For Xcode 26.6 with the iOS 26.5 SDK used in this validation:

```sh
xcode-select -p
xcodebuild -checkFirstLaunchStatus
xcodebuild -downloadPlatform iOS -buildVersion 26.5 -architectureVariant arm64
xcrun simctl list runtimes
```

Apple documents the download/import options in [additional Xcode components](https://developer.apple.com/documentation/xcode/downloading-and-installing-additional-xcode-components). Download completion and an eligible simulator destination are prerequisites; an older installed runtime alone may not satisfy Xcode. Preserve existing simulator devices and their data.

If the runtime is available but Xcode still reports a missing iOS platform, inspect `xcrun simctl runtime match list -v`. This host's SDK build 23F81a defaulted to a runtime that was absent, while the installed iOS 26.5 runtime was build 23F73. The supported host override repaired destination discovery:

```sh
# Apply only when these SDK/runtime build numbers match your environment.
xcrun simctl runtime match set iphoneos26.5 23F73 --sdkBuild 23F81a
xcodebuild -showdestinations -project mobile/budgee_app/ios/Runner.xcodeproj -scheme Runner -configuration Debug -sdk iphonesimulator
```

Inspect the available destinations, not just the command's exit code. Clear this SDK-specific override with `xcrun simctl runtime match set iphoneos26.5 --default --sdkBuild 23F81a`. See [native toolchain validation](native-toolchain-validation.md) for actual installation and destination results; these do not establish a full native app build.

### Reproduce the builds

Run `flutter doctor -v`, resolve platform toolchain errors, and then run from `mobile/budgee_app` with locked Dart dependencies:

```sh
flutter pub get --enforce-lockfile
flutter build apk --debug --no-pub
flutter build ios --simulator --debug --no-pub
```

The iOS command requires macOS with a compatible installed simulator runtime. A missing simulator destination or CocoaPods/Ruby problem is a toolchain blocker; it is not proof of an app build pass. These builds do not validate release signing or secure-storage behavior. Run the configured app on a device/simulator to verify signup/email confirmation, session persistence/refresh, tenant changes and retry keys. See [validation](validation.md) for actual results.
