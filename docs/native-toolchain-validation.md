# Native toolchain repair evidence

Follow-up to the [independent foundation audit](foundation-independent-validation.md), on `feat/fix-native-builds` based on `4f21b4c`. Repairs began October 10, 2026, were paused October 11, and resumed October 13 (Asia/Manila). The earlier failures remain historical evidence; this report records subsequent checks separately.

The only app configuration change is an explicit merge override in the Android debug manifest. Dart/C# application behavior, API contracts, financial rules, migrations, dependency locks and supplied references are unchanged. No production records or provider credentials are used. SDKs are installed outside the checkout; logs and generated files stay in ignored `artifacts/`.

## Executed checks

| Check | Result | Actual evidence |
|---|---|---|
| .NET discovery and locked backend verification | PASS, local | .NET 10.0.401 selected in a new shell; Release build has 0 warnings/errors; 37 tests pass, 0 failed/skipped, against disposable PostgreSQL; EF reports no model drift |
| Locked Flutter verification | PASS, local | Flutter 3.47.7 / Dart 3.13.5; formatter reports 20 files and 0 changes; analysis is clean; 11 tests pass |
| CocoaPods repair | PASS, tooling | Homebrew CocoaPods 1.17.0 works on Apple Silicon; the old system Ruby/Intel installation is preserved |
| Android SDK / NDK installation | PASS, tooling | API 36, build-tools 36.0.0, platform-tools, JDK 21 and NDK 28.2.13676358 installed; Flutter doctor accepts the Android toolchain and licenses |
| NDK archive/compiler verification | PASS, tooling | Official r28c archive is 952,495,160 bytes with SHA-1 `fc20a6bf15a30fb3428c9b60a7308793a362dc6d`; installed `clang --version` succeeds |
| Android debug APK baseline | FAIL, local | Fresh `3d224a7` checkout: `:app:processDebugMainManifest` fails because debug `usesCleartextTraffic=true` conflicts with main `false`; exit 1 after 849.5s. API 35 was installed automatically during this build |
| Android debug APK after manifest repair | PASS, local | Clean tracked `ae664e8` checkout with the same locked Dart dependencies: exit 0 after 709.7s, `app-debug.apk` produced. CMake 3.22.1 installed automatically during the rebuild |
| Android packaged artifact | PASS, local | APK ZIP integrity, Flutter assets/native libraries and APK v2 signature verified; package `com.techcoeur.budgee_app`, min API 24, target API 36, arm64-v8a/armeabi-v7a/x86_64. Packaged debug cleartext=true and backups=false; base manifest cleartext=false preserved |
| iOS 26.5 arm64 simulator runtime | PASS, tooling | Official Xcode installer resumed October 13 from zero and completed: `Done.`, exit 0. Runtime 26.5 / build 23F73 is available, Ready and signature Verified; the original iOS 17.2 runtime remains available |
| Xcode simulator destination/settings | PASS, tooling after repair | Initial post-install check still showed no eligible destinations despite exit 0. The SDK default selected absent runtime build 23F81a. A scoped SDK/runtime override selects installed 23F73; Debug destination discovery lists the generic simulator and iOS 26.5 iPhone/iPad destinations. Generic simulator build-settings discovery succeeds with `PLATFORM_NAME = iphonesimulator` |
| Flutter toolchain doctor | PASS, tooling | Xcode 26.6, CocoaPods 1.17.0 and Android SDK/JDK/licenses accepted; `No issues found!`. This does not establish an app build or native device pass |
| iOS simulator app build | PASS, local | Fresh detached checkout of `3d224a7`, locked Dart restore, then `flutter build ios --simulator --debug --no-pub`: exit 0, Xcode compilation 186.0s, `Runner.app` produced. Bundle/executable/Flutter assets checked; Runner and App.framework contain arm64 and x86_64 simulator binaries; minimum iOS 15.0 |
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

## Native build follow-up

On October 14, 2026 (Asia/Manila), native builds were started one at a time from a fresh detached worktree of `3d224a7`. It contained no generated app build output or local provider configuration before restore. Existing SDK/package/Gradle caches are reused; this is not a cold-cache or byte-for-byte reproducibility claim. `flutter pub get --enforce-lockfile` passed without dependency or lockfile changes. Android wrapper/AGP/Kotlin versions are preserved; native Gradle transitive dependencies are not separately locked by the existing project.

```sh
# To reproduce the repaired builds from the repository root:
git checkout ae664e8
cd mobile/budgee_app
flutter pub get --enforce-lockfile
flutter build ios --simulator --debug --no-pub
flutter build apk --debug --no-pub
```

The completed iOS bundle has identifier `com.techcoeur.budgeeApp` and is a simulator debug build. No development Supabase/API configuration was supplied; the app's existing setup-pending state applies. Building the native plugins does not verify platform secure storage or a live financial flow.

The first Android build failed on the debug/main manifest attribute conflict. The debug variant now declares `tools:replace="android:usesCleartextTraffic"`, using Android's [attribute merge marker](https://developer.android.com/build/manage-manifests#attribute_markers), to preserve its existing development HTTP setting. The base manifest still disables cleartext traffic and backups. This does not change API URL validation or financial behavior.

To reproduce that failure, check out `3d224a7`, restore locked Dart packages and run `flutter build apk --debug --no-pub`; it exits 1 at `:app:processDebugMainManifest`. Commit `ae664e8` contains the scoped debug manifest repair. The rebuild succeeded with the same source checkout and populated caches; the tracked tree remained clean. The additional API 35 and CMake 3.22.1 requirements are now explicit in setup commands. An SDK XML version warning was reported before the automatic API 35 installation; this is recorded as a tooling warning, not a passing zero-warning result.

Build evidence is retained in that checkout's ignored `artifacts/native-locked-restore.log`, `ios-simulator-build.log`, `ios-simulator-build.exit`, `ios-build-artifact-verification.json`, `android-debug-build.log` (failure), `android-debug-build-fixed.log` (passing rebuild), `android-debug-build-fixed.exit`, `android-apk-signature.log`, `android-apk-badging.log`, `android-apk-manifest.log` and `android-build-artifact-verification.json`.

The APK is 166,813,675 bytes, SHA-256 `e72f62036daff70a722b406b16ab48f27b97b5dc09b2fdcfaed74b8cd881339a`. These identities describe this local output, not a guarantee that future debug builds have identical bytes. The iOS output is `mobile/budgee_app/build/ios/iphonesimulator/Runner.app`, also packaged as ignored `artifacts/budgee-ios-simulator-debug.zip` for copying to a simulator environment. The Android output is `mobile/budgee_app/build/app/outputs/flutter-apk/app-debug.apk`.

Both requested debug builds now pass locally. Native launch, Keychain/Keystore, live authentication/financial UI, device behavior, release signing, remote CI and production checks remain unverified. Existing 37 backend and 11 Flutter results above are from the earlier toolchain repair; they were not rerun for this debug-only manifest change. The native build and packaged-manifest checks directly exercise the changed configuration.
