# BG-13 native release validation

Updated November 15, 2026 (Asia/Manila), based on merged main `76cd765`.

## Local results

Flutter 3.47.7 and the existing host Android/Xcode toolchains were reused without changing installations. In a new worktree, `flutter pub get --enforce-lockfile` passed. `pubspec.lock` remained unchanged.

| Check | Result |
| --- | --- |
| Android release compilation | PASS: `flutter build apk --release`, 25.0 seconds Gradle execution, 56.2 MB reported APK |
| iOS device release compilation | PASS: `flutter build ios --release --no-codesign --no-pub`, 42.0 seconds Xcode compilation, 19.7 MB reported app |
| Android signing status | UNSIGNED: build-tools 36.0.0 `apksigner verify` rejected the APK with missing META-INF/MANIFEST.MF |
| iOS signing status | UNSIGNED: `codesign -dv` reports code object is not signed at all |
| Remote native CI | PASS: Android and iOS release jobs succeeded on PR #5 head `ad26267522daff413036bec1875ce36cdeb1359b`; check diagnostics show both jobs completed successfully. The later PR #8 merge also passed its required checks. |
| Release HTTP policy | Source review: release configuration allows only HTTPS API origins; HTTP is limited to local hosts in debug mode. The Android release manifest disables cleartext traffic and backups; iOS has no ATS exception. Policy tests pass; physical release verification remains pending. |
| Signing configuration review | No keystore, provisioning profile, certificate, or signing password is tracked; native CI has no signing secrets and only uploads unsigned verification artifacts. Android application ID is `com.techcoeur.budgee_app`; iOS bundle ID is `com.techcoeur.budgeeApp`. These are recorded as existing identifiers and have not been changed. |
| Flutter regression suite | PASS: 34 tests, including release/debug API URL policy tests, on November 15, 2026. |
| Physical-device HTTP rejection | Pending; source validation alone does not establish installed-release behavior |
| Physical-device storage and OS backup/restore | Pending; see BG-10 evidence for simulator/emulator lifecycle results |
| Protected distribution signing | Pending; no signing material was supplied or distribution performed |

Android APK SHA-256: `b137c81fdf63b0dadd965c0743ce3bd152d29b1382afdf21d0d436099d9b3b63`. Outputs remain ignored under the local app build directory.

An initial `flutter build apk --release --no-pub` failed because the generated Android registrant included `integration_test`, while the release classpath excludes it. Running the normal release build regenerated the registrant without the development plugin and passed. The pinned Flutter tool's `injectPlugins(releaseMode: true)` filters development dependencies. Use the normal build preparation after the locked restore; do not manually edit generated registrants. CI also checks that build preparation leaves the lockfile unchanged.

## CI and reproduction

The native-builds workflow uses Flutter 3.47.7, Ubuntu 24.04 with Java 17 for Android, and macOS 15 for iOS. Each runner prints its toolchain report, restores the locked dependencies and produces an unsigned release artifact retained for seven days. No provider configuration or signing secrets are supplied. These artifacts show the setup-pending screen and are build verification outputs, not store distributions. The hosted Android and iOS jobs passed on PR #5 and the PR #8 merge check set.

The API URL policy has direct unit coverage in `test/config_test.dart`: release mode rejects HTTP, including the local development hosts, while debug mode accepts only the configured local HTTP hosts. The full Flutter test suite passed with this coverage. This policy test does not replace installing a release on physical devices.

From `mobile/budgee_app`:

```sh
flutter pub get --enforce-lockfile
flutter build apk --release
git diff --exit-code -- pubspec.lock
# On macOS with Xcode and CocoaPods:
flutter build ios --release --no-codesign
git diff --exit-code -- pubspec.lock
```

Before closure, install an appropriately signed release on physical devices using synthetic accounts; verify HTTP-origin rejection, secure session lifecycle and backup/restore behavior on each platform. Review final bundle identifiers, signing teams and protected CI signing inputs before distribution. Record device/OS versions, artifact identity and observed outcomes. BG-13 remains In Progress until these unresolved criteria have evidence.
