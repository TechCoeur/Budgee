# Native toolchain repair evidence

Follow-up to the [independent foundation audit](foundation-independent-validation.md), on `feat/fix-native-builds` based on `4f21b4c`. Repairs began October 10, 2026, were paused October 11, and resumed October 13 (Asia/Manila). The earlier failures remain historical evidence; this report records subsequent checks separately.

Application modules, API contracts, financial rules, migrations, dependency locks and supplied references are unchanged. No production records or provider credentials are used. SDKs are installed outside the checkout; logs and generated files stay in ignored `artifacts/`.

## Executed checks

| Check | Result | Actual evidence |
|---|---|---|
| .NET discovery and locked backend verification | PASS, local | .NET 10.0.401 selected in a new shell; Release build has 0 warnings/errors; 37 tests pass, 0 failed/skipped, against disposable PostgreSQL; EF reports no model drift |
| Locked Flutter verification | PASS, local | Flutter 3.47.7 / Dart 3.13.5; formatter reports 20 files and 0 changes; analysis is clean; 11 tests pass |
| CocoaPods repair | PASS, tooling | Homebrew CocoaPods 1.17.0 works on Apple Silicon; the old system Ruby/Intel installation is preserved |
| Android SDK / NDK installation | PASS, tooling | API 36, build-tools 36.0.0, platform-tools, JDK 21 and NDK 28.2.13676358 installed; Flutter doctor accepts the Android toolchain and licenses |
| NDK archive/compiler verification | PASS, tooling | Official r28c archive is 952,495,160 bytes with SHA-1 `fc20a6bf15a30fb3428c9b60a7308793a362dc6d`; installed `clang --version` succeeds |
| Android debug APK | PENDING | Build was paused at the user's request to prioritize the iOS runtime. No completed APK is present; cancellation returned exit 0 and is not a build pass |
| iOS 26.5 arm64 simulator runtime | PASS, tooling | Official Xcode installer resumed October 13 from zero and completed: `Done.`, exit 0. Runtime 26.5 / build 23F73 is available, Ready and signature Verified; the original iOS 17.2 runtime remains available |
| Xcode simulator destination/settings | PASS, tooling after repair | Initial post-install check still showed no eligible destinations despite exit 0. The SDK default selected absent runtime build 23F81a. A scoped SDK/runtime override selects installed 23F73; Debug destination discovery lists the generic simulator and iOS 26.5 iPhone/iPad destinations. Generic simulator build-settings discovery succeeds with `PLATFORM_NAME = iphonesimulator` |
| Flutter toolchain doctor | PASS, tooling | Xcode 26.6, CocoaPods 1.17.0 and Android SDK/JDK/licenses accepted; `No issues found!`. This does not establish an app build or native device pass |
| iOS simulator app build | PENDING | Runtime prerequisite is repaired. A full app build has not been rerun; destination and build-settings discovery have been verified in this installer stage |
| Native device / secure storage | NOT VERIFIED | Neither SDK installation nor widget tests prove Keychain/Keystore, session persistence, user switching or retry behavior on a native target |
| Remote CI / Supabase / Render / production | NOT VERIFIED | No remote run, live provider check, deployment or release signing performed in this follow-up |

## Reproduction

Follow [development setup](development.md#macos-toolchains), with the pinned .NET/Flutter SDKs on `PATH`. Run the existing validation scripts; no new SDK versions or dependency upgrades are needed:

```sh
bash scripts/validate-foundation.sh backend
bash scripts/validate-foundation.sh mobile
xcodebuild -downloadPlatform iOS -buildVersion 26.5 -architectureVariant arm64
xcrun simctl list runtimes
xcodebuild -showdestinations -project mobile/budgee_app/ios/Runner.xcodeproj -scheme Runner -configuration Debug -sdk iphonesimulator
```

Check the installer log and installed runtime rather than relying solely on an exit code. The cancelled initial Xcode download printed `Download was cancelled.` but returned exit 0. Preserve existing simulator runtimes, devices and data.

For this host, `xcrun simctl runtime match list -v` showed SDK build 23F81a as the default runtime, with no preferred match. The downloaded 26.5 runtime was build 23F73. Selecting that installed build through the public `simctl` interface repaired destination discovery without editing Xcode or the app:

```sh
xcrun simctl runtime match set iphoneos26.5 23F73 --sdkBuild 23F81a
```

This is a host setting scoped to that SDK build. Inspect your own installed SDK/runtime build numbers before applying it. To revert this override, use `xcrun simctl runtime match set iphoneos26.5 --default --sdkBuild 23F81a`. The selected Xcode's `simctl runtime` help describes the matching policy; [Chromium's simulator tooling](https://chromium.googlesource.com/chromium/src/+/refs/tags/124.0.6352.2/ios/build/bots/scripts/iossim_util.py) also uses this supported interface to select installed runtime builds.

Local evidence: `artifacts/toolchain-backend-validation.log`, `toolchain-mobile-validation.log`, `new-terminal-sdk-check.log`, `android-sdk-install.log`, `android-ndk-checksum.log`, `android-ndk-verification.log`, `android-doctor-after-install.log`, `android-build-after-repair.log`, `xcode-first-launch-repair.log`, `ios-runtime-install.log`, `ios-runtime-install-resumed.log` and `ios-runtime-install-2026-10-13.log`. These artifacts are ignored and not committed.

Completed installer verification is retained in `artifacts/ios-runtime-verification.log`, `ios-runtimes-after-install.json`, `ios-runtime-images-after-install.json`, `toolchain-doctor-after-ios-install.log`, `ios-runtime-match-before.json`, `ios-runtime-match-after.log`, `ios-destinations-after-install.log` (no eligible destinations), `ios-destinations-after-match.log` (eligible destinations) and `ios-debug-settings-after-match.log`. An exit code alone is insufficient: the unsuccessful destination listing also returned 0.

The supplied Gherkin-to-assertion mapping and financial/ownership coverage remain in the independent audit. Native checks add platform evidence; they do not certify the entire MVP or production readiness.
