# BG-10: authentication and recovery validation

Work resumed November 6, 2026 (Asia/Manila), from main `d61cf64` on `feat/bg-10-authentication`. BG-9 and BG-11 are Done; BG-10 and dependent BG-13 remain In Progress until the live/native criteria below have evidence. Original BRD, specification and design files are unchanged.

## Delivered behavior

Login offers password reset without requiring the old password. Signup confirmation and recovery use the exact redirect `com.techcoeur.budgee://auth-callback`, registered on Android/iOS. The locked Supabase SDK performs PKCE exchange and identifies password-recovery sessions; the app rejects other callback origins/paths and implicit token fragments. PKCE verifiers now use native secure storage, isolated by provider host, alongside the existing secure session store. SDK debug logging is disabled.

Recovery sessions show a new-password form before loading financial data. Passwords require 12 characters and a matching confirmation; Supabase still enforces its configured policy. Successful updates clear the local session and require a fresh sign-in. A secure recovery marker preserves the recovery gate across normal process restarts. Reset requests produce the same response for unknown accounts, quotas and delivery errors; no provider error text or token is shown.

Supabase error redirects may repeat error fields in both query and fragment and add an `sb` marker. The callback accepts only single-valued error fields and that marker in this case, with a real nonempty error required. Raw access/refresh tokens and mixed authorization codes remain refused. Signed-out errors reset the form so an earlier delivery/success notice cannot mask the safe recovery error.

An identity/session generation now scopes API clients and resets the entire navigation tree when a user signs out, changes account or enters recovery. This drops open record/payment drafts and in-memory request state. Requests verify the generation before sending and after receiving responses. A delayed request from A cannot acquire B's token, display A's response under B, or sign B out because A's response was rejected. A rejected refresh or API 401 returns the app to authentication; a financial write is never replayed automatically. Transient refresh failures remain retryable without exposing the SDK error.

Persistent idempotency receipts remain isolated by provider host and user. They contain random keys and hashed intents, with no financial payload. Retaining these receipts for the same user protects a manually retried uncertain payment from duplication after sign-in. No cross-account draft, operation or automatic retry queue is retained. Local logout blocks re-entry until local cleanup finishes; network failure may prevent remote token revocation, so existing JWTs can remain valid until provider expiry.

## Gherkin and evidence

| Acceptance scenario | Automated/local evidence | Outstanding criterion |
|---|---|---|
| Recover an account | Real locked SDK with simulated HTTP provider: reset challenge/redirect, code exchange, recovery gate, password update and session clearing; recovery form validation; secure verifier namespace checks | Real email delivery/confirmation, cold/warm native link opening, expired/reused links, provider password update and fresh sign-in on Android and iOS |
| Expired session cannot write | Rejected-refresh test never returns expired access token; API 401 causes sign-out with exactly one request; no automatic write replay; identity change while obtaining a key sends zero requests | Real provider expiry/revocation and an API/device confirmation proving unchanged cash in a disposable wallet |
| Switch accounts safely | Widget test switches A to B while an income draft is open: draft and navigation disappear, A's displayed amount is replaced; delayed old responses and rejects cannot affect B; secure request-key isolation | Real two-account UI session, background/foreground, process restart and native secure-storage checks on both platforms |

Local verification: locked Flutter 3.47.7 / Dart 3.13.5; formatter clean; analyzer clean; all 25 unit/widget/SDK tests pass. Tests use simulated HTTP responses and mocked native storage unless explicitly identified as native below. Backend application code and database schema are unchanged. CI exposed a pre-existing helper HTTPS fixture failure; its local server now sends an explicit HTTP Content-Length and has deterministic IPv4 hostname resolution. The failing Linux fixture reported curl exit 56 while reading an EOF-delimited TLS response; the complete HTTP frame avoids depending on an unclean TLS close. All 14 helper tests pass locally, including trusted/incorrect-host/untrusted-certificate cases and private-stdin transport. Production transport behavior is unchanged. No new live-provider test run is claimed.

The Flutter SDK's `integration_test` package and its dependencies are added to the lockfile; existing dependency versions are preserved. CI and the local validation script format-check the integration test alongside application/test code.

## Native storage check

`mobile/budgee_app/integration_test/secure_auth_storage_test.dart` exercises the actual platform plugin with synthetic session, PKCE and request-key sentinels in a unique namespace. It checks storage identity separation and cleanup. Running `seed` and `verify` in separate app launches checks process persistence; it does not test provider credentials, full UI session lifecycle, physical-device protections or OS backup/restore.

```sh
cd mobile/budgee_app
flutter pub get --enforce-lockfile
# Use the same unique RUN_ID and device for these two separate processes.
flutter test integration_test/secure_auth_storage_test.dart -d DEVICE_ID --no-pub --no-uninstall \
  --dart-define=STORAGE_RUN_ID=UNIQUE_RUN_ID --dart-define=STORAGE_PHASE=seed
flutter test integration_test/secure_auth_storage_test.dart -d DEVICE_ID --no-pub --no-uninstall \
  --dart-define=STORAGE_RUN_ID=UNIQUE_RUN_ID --dart-define=STORAGE_PHASE=verify
```

Preserve the installation between phases: Android removes app data and Keystore keys on uninstall. `--no-uninstall` is essential for this process-restart check. Only the unique test namespace is cleaned. If seed succeeds and verify is interrupted, rerun verify with the same RUN_ID to clean those sentinels. Existing user keys are never deleted by this test. The integration-test driver also permits attaching to a directly built/running test target when host VM-service discovery fails; install updates in place rather than uninstalling the seed app.

On November 6, 2026, both native test launches passed on a fresh iPhone 16 simulator with iOS 26.5 / build 23F73. The seed process wrote synthetic values and exited successfully; the verify process read the same session/verifier/idempotency key after a separate build/install/launch, confirmed namespace isolation, deleted its sentinels and verified deletion. Both commands exited 0. Xcode compilation took 171.2 seconds (seed) and 75.5 seconds (verify). This verifies the real iOS Keychain plugin and process persistence in the simulator; it is not an Android or physical-device/provider pass. Local logs are retained in ignored `artifacts/bg10/ios-storage-seed.log`, `ios-storage-verify.log` and `unit-widget-sdk-tests.log`. No Android emulator is installed on this host, so equivalent Keystore/device checks remain blocked.

## App build artifacts

The Android debug APK and iOS simulator debug app both build successfully from the implemented mobile source. Android compilation took 356.3 seconds and reported the existing SDK XML-version tooling warning. APK ZIP integrity and signature verification pass; the packaged callback scheme/host is present. iOS compilation took 224.1 seconds; the packaged `Info.plist` registers the callback and disables Flutter's competing deep-link router. These are debug/simulator artifacts, not store-signed distribution builds. No live configuration was supplied.

The APK is 168,221,551 bytes with SHA-256 `aa167c2cf4d4e27ae804c4a982bd1b96935e11b7965c1060d8407386e29233eb`. Outputs are `mobile/budgee_app/build/app/outputs/flutter-apk/app-debug.apk` and `mobile/budgee_app/build/ios/iphonesimulator/Runner.app`. Sanitized [local evidence](evidence/bg-10-local-validation-2026-11-06.json) records the source revisions, test scope and remaining criteria. Ignored `artifacts/bg10/` retains build logs and packaged-manifest/signature details. Native callback registration is verified; a real email-to-app callback flow remains outstanding.

## Real-provider closeout procedure

1. In the development Supabase project, retain existing settings and add the exact redirect `com.techcoeur.budgee://auth-callback` to Authentication → URL Configuration → Redirect URLs. Confirm email confirmation is enabled and a 12-character-or-stronger password policy is configured. Keep default confirmation/recovery email links that complete Supabase verification and redirect with a PKCE code; custom token-hash templates need a separate supported implementation. Do not introduce wildcard redirects or move secrets into the app.
2. Build/install the app with the existing ignored `config/local.json` containing only the API origin, Supabase HTTPS origin and publishable key. Use disposable accounts and a disposable wallet; keep credentials and reset URLs out of logs, screenshots and Git.
3. Request a reset from the app and open its email on the same device. Confirm only the recovery form is visible, money is not loaded, a compliant matching password succeeds, and a fresh login works. Repeat with a stopped app and with the app already running. Restart mid-recovery and confirm the gate remains. Reuse/expire a link and verify the generic actionable error. Test unknown email, delivery outage and quota responses without account disclosure.
4. Let a real session expire, then invalidate/revoke its refresh token in the development provider. Attempt one financial confirmation. Verify API rejection and unchanged cash/payment/receipt facts, and that the app returns to sign-in. Separately check transient offline refresh and foreground recovery without an automatic write retry.
5. With A signed in, open records and a payment/record draft; sign out and sign in as B. Confirm A's records, draft text and tokens are unavailable. Repeat across app restarts and background/foreground. Inspect native secure storage, backups, and provider/session cleanup on Android and iOS. Keep only sanitized results and source/build identities as evidence.

References: [Supabase native deep linking](https://supabase.com/docs/guides/auth/native-mobile-deep-linking), [password-based authentication](https://supabase.com/docs/guides/auth/passwords), and the locally inspected locked `supabase_flutter` 2.18.2 / `gotrue` 2.27.3 APIs. Provider configuration, real credentials and a supported Android runtime are needed to finish the remaining checks. The app's new callback must be allowlisted before live recovery can succeed. No provider setting, password, production data or deployment was changed in this implementation.

## Live validation preparation follow-up

While preparing the configured iOS simulator, the sign-in form was found to apply the 12-character new-password policy to existing passwords. Sign-in now requires a nonempty password and lets Supabase validate it; account creation and password recovery retain the 12-character minimum. Two widget regressions cover existing shorter passwords and the retained registration policy. Analyzer is clean and all 27 mobile tests pass. The prior native artifact/storage results above remain scoped to their recorded source revision; live email recovery and the remaining financial API/device checks are still pending.

## November 14 live validation

This section supersedes the outstanding status of checks actually completed below; the November 6 build and test records remain historical evidence.

| Check | Result and evidence |
|---|---|
| Real recovery delivery and warm iOS callback | PASS. Operator received the recovery email through custom Google SMTP. Opening the link in simulator Safari displayed only the new-password form (operator screenshot observed). No reset URL or credential is retained here. |
| Provider password update and fresh sign-in | PASS. Operator submitted the new password and reported return to sign-in. Supabase auth-service logs show password update 200, local logout 204, then password sign-in 200. Once the local backend was started, the agent observed the authenticated money plan. |
| Signed-in process restart | PASS. Agent terminated and launched the iOS app; the second account's own money plan loaded without another sign-in. |
| Sign-out and signed-out restart | PASS. Agent signed out from More, observed sign-in, terminated/relaunched the app, and observed sign-in again. Supabase logged local logout 204. |
| Cold recovery and restart during recovery | PASS. After a reset request, the agent terminated the app before the operator opened the email link in simulator Safari. The new-password form opened; another terminate/relaunch preserved that gate. Operator completed the update; the agent observed the password-updated notice on sign-in. |
| Second real account on the same installation | PASS for the observed transition. The operator created another account; its money plan displayed different amounts from the first account, and its income list was empty. Account identity is operator-reported; provider user-detail inspection was unavailable when browser control timed out. This does not independently establish all record categories or secure token contents. |
| Draft and navigation after process restart | PASS. Agent entered an unsaved income-name marker, terminated/relaunched the app, observed the home screen, an empty income list, and a new income form with empty fields. No financial save was performed. In-memory account-switch draft disposal is separately covered by the widget test. |
| Confirmed-email signup | PASS with mixed evidence: operator reports confirming through the signup email; the authenticated dashboard shows a confirmation timestamp, and the agent observed successful account sign-in. Read-only `/auth/v1/settings` reports email provider enabled, signup enabled and `mailer_autoconfirm=false`. The exact confirmation tap/native callback was not independently observed. |
| Expired session financial writes | PASS in the isolated PostgreSQL/API regression. A signed expired JWT cannot pay or reserve an existing obligation: both return 401/no-store, and wallet, income events, debts, obligations, payments, audits and idempotency receipt counts match the snapshots before rejection. This is a local signing fixture, not a real-provider/device expiry pass. |

The initial post-login connection error was caused by the local backend being stopped. After the operator ran `run-development-api.py --port 5081` and reported PASS, retry loaded the money plan. Database passwords, application passwords and Google app passwords are separate; none are stored in these validation artifacts.

Code review found the opening-balance screen still calling the SDK's sign-out directly. It now uses the shared authentication controller, consistently applying the local cleanup and timeout used by the dashboard. A widget regression verifies that signing out from onboarding removes its unsaved opening-balance draft and that the next user receives an empty form.

Automated checks on source `48a0f12`: 100 backend tests against disposable PostgreSQL containers, 28 mobile tests, 14 Python helper tests, clean analyzer and formatter. The later recovery-error and expiry-helper follow-ups increase the totals to 30 mobile tests and 17 helper tests, all passing. Backend application code is unchanged. Nine additional checks against the running development API reject absent, malformed and unsigned bearer tokens on wallet reads and financial writes with 401/no-store and redacted authentication headers. These do not substitute for a real signed provider token reaching its expiry.

Android native secure-storage seed and verify now both pass on a Pixel 7 emulator (Android 15 / API 35, Google APIs arm64-v8a). The SDK emulator/image and task-specific AVD `Budgee_BG10_API35` were added for this check; existing SDK packages and devices were retained. Session, verifier and request-key sentinels persist across separate app launches and an in-place APK update, remain separate from another identity namespace, and are deleted and verified absent in the final phase. Only synthetic data was used. The emulator was shut down after verification.

Initial Android attempts exposed runner issues: VM-service discovery failed, and the default post-test uninstall removed Android app keys before verification. The successful run directly built each test target, installed with `adb install -r`, launched separately and attached `integration_test/driver.dart` to the VM service. Both preserved-installation phases exited 0. The documented Flutter test procedure now includes `--no-uninstall`; Android uninstall persistence is not a supported expectation. This verifies the platform plugin in an emulator, not hardware-backed protection or OS restore behavior.

Sanitized results and hashes of local test logs are recorded in [November 14 evidence](evidence/bg-10-validation-2026-11-14.json). Logs remain in ignored `artifacts/bg10/` and are not uploaded with credentials or reset links.

The updated iOS simulator/debug app also builds successfully on `48a0f12` (37.0 seconds of Xcode compilation) and was installed in place and launched on the existing validation simulator. After reconnecting computer control, the agent observed the restored second-account money plan on this artifact. The earlier recovery checks above preceded this rebuilt artifact. This is not a store-signed release. Backend and mobile [pull-request CI](https://github.com/TechCoeur/Budgee/actions/runs/43553784878) pass on `2f92ce5`, including migration and container checks. The Supabase Preview check is skipped; no release-preview pass is claimed.

For the cold-start recovery follow-up, the agent signed out the second account, requested one recovery message, observed the generic delivery notice, and explicitly terminated the app before asking the operator to open the newest link in simulator Safari. The callback and recovery-restart results are recorded below.

### Recovery-error compatibility follow-up

The cold-start follow-up above subsequently passed, including another process restart while recovery remained active and the operator's completed password update. Reusing the link did not regain recovery access, but revealed stale success/delivery feedback. Inspection of the locked SDK and sanitized callback shape identified two Supabase error formats: fragments include an `sb` marker, and PKCE errors can repeat error fields in both query and fragment. The strict predicate originally refused these supported shapes. The fix accepts only error fields plus the marker, rejects marker-only callbacks and token-bearing/mixed-code payloads, and replaces stale signed-out forms with a generic actionable error. The SDK regression proves zero credential-exchange requests and no session creation for these errors. See Supabase's [error redirect implementation](https://github.com/supabase/auth/blob/master/internal/api/verify.go).

The exact browser/provider failure path was independently reproduced with synthetic invalid OTPs: Safari → real Supabase verification → native app callback. Before the compatibility fix the callback was refused; after the fix the app clears the visible unsent form marker and displays the generic recovery error without showing provider details or financial data. Simulator accessibility can expose the underlying app while Safari's Open dialog is still visible; screenshots were used to complete and verify the actual handoff. Temporary shape-only diagnostics were removed before commit; no reset URL or token was recorded.

With explicit operator approval, email-link expiry was temporarily changed from 3600 to 60 seconds for an unused-link check, then restored to 3600 and verified in the dashboard. The operator received the message, left it unopened beyond the expiry wait and opened it in simulator Safari; no recovery access was granted, though this attempt initially exposed the feedback bug described above. After the fix, the operator reopened that same genuinely expired, unused email link in simulator Safari. The native app displayed the safe recovery error and remained signed out. The synthetic OTP probe is recorded separately.

### Real session-expiry helper

`scripts/verify-bg10-session-expiry.py` uses the existing verified HTTPS/private-stdin transport. Run it in a second interactive terminal while the local API remains running. It accepts the disposable account's password at a hidden prompt, checks a real sign-in/refresh and authenticated financial snapshots, revokes only that app identity's sessions via its own supported global sign-out call, waits for genuine JWT expiry plus the API's 30-second tolerance, and expects 401/no-store for payment/reservation probes. Those probes use a random absent obligation ID, avoiding modifications even if endpoint authorization regresses. An isolated database regression separately covers an existing payable obligation. The helper then verifies rejected refresh, a fresh sign-in and identical financial snapshots. Passwords, tokens and snapshots stay in process memory; the saved report contains only sanitized statuses and a snapshot hash.

The helper requires a token lifetime of at most 600 seconds and sends no financial probe while the token remains valid. The operator approved a temporary 300-second access-token policy, with restoration to 3600 after the live check. Its policy must be restored even if the check stops. It does not rotate signing keys, change passwords or affect dashboard login sessions. Test coverage checks the expiry guard, 401/no-store requirements and the targeted revocation request.

### iCloud delivery follow-up

The original second test account did not receive its reset mail in iCloud. The account exists, and auth-service logs show its two recovery requests completed with HTTP 200 at 11:27 and 11:30 (Asia/Manila). Both reset messages appear in the configured sender's Sent folder. No bounce was found in a scoped sender-mailbox search. These facts establish request acceptance and sender submission, not delivery into the recipient inbox. An alternate account was used for the isolation check.

Public DNS checks using the system resolver and Google Public DNS found no TXT/SPF record at the sender domain, no DMARC record, and no DKIM key at the conventional `google._domainkey` selector. An alternative DKIM selector was not excluded. Missing mail authentication is a delivery concern, not a proven iCloud root cause. No DNS or mail policy was changed. See [mail authentication follow-up](bg-10-mail-delivery.md) for the concrete setup and verification steps.

### Criteria still required for closure

The real-provider expiry helper passed: both expired financial requests returned 401/no-store, revoked refresh was rejected, fresh sign-in succeeded, and financial snapshots were unchanged. On iOS, foregrounding the revoked session returned to sign-in and discarded the unsaved expense draft before submission. The access-token and email-link lifetimes were both restored to 3600 seconds and verified in the dashboard.

- BG-10 native/provider acceptance checks have passing evidence; human review remains before release.
- Physical-device protections, backup behavior and release signing remain under BG-13.
- Review of the implementation and evidence before release. BG-10 remains In Progress awaiting human review; BG-13 retains physical-device and release validation.

The latest push CI exposed a disposable PostgreSQL initialization race: socket readiness briefly succeeded on the temporary initialization server before its shutdown. The container smoke script now waits for TCP readiness and uses TCP for bootstrap/migrations. A fresh local container build and the complete smoke/migration check passed after this change; CI on `371e90c` subsequently passed all four backend/mobile push and pull-request checks; Supabase Preview was skipped.

### Android real-provider lifecycle follow-up

The operator confirmed successful sign-in and the money plan on Android. After an agent-controlled force-stop/relaunch, the operator confirmed session persistence without another sign-in. The operator then signed out and confirmed the sign-in screen. After another agent-controlled force-stop/relaunch, the operator confirmed the app remained signed out. A fresh email link opened recovery from the closed app. In a separately controlled check, the operator opened a fresh link once, then the agent force-stopped/relaunched only the app; the operator confirmed “Choose a new password” remained visible without reopening the link. A screenshot of an already-opened link shows safe rejection at sign-in. The operator then completed the password update and confirmed sign-in with the new password reached the money plan. The operator also confirmed switching to the original disposable account displayed its own money plan and an empty new-expense name after an unsaved draft; no expense was saved. These UI results are operator observations; Android is not available in the computer-use app inventory.

### Native acceptance evidence summary

| Scenario | iOS simulator | Android emulator | Server / automated evidence |
| --- | --- | --- | --- |
| Recover an account | Warm/cold recovery, restart during recovery, operator password update and fresh sign-in passed | Operator-confirmed cold recovery, restart persistence, password update and fresh sign-in passed | Locked SDK/provider-response tests and widget validation pass |
| Switch accounts safely | Distinct account data and draft/navigation cleanup observed | Operator confirmed own money plan and empty new-expense name after account switch | Identity epoch, delayed-response and request-key isolation checks pass |
| Expired session cannot write | Revoked expiry returned to sign-in and removed unsaved draft before submission | Operator confirmed sign-in and discarded unsaved draft after genuine revoked-session expiry | Real expired provider probes return 401/no-store with identical financial snapshots; isolated existing-obligation DB regression also preserves audit/receipt facts |

UI expiry prevention and server write rejection are separate observations: the native iOS app cleared access before submission, while the helper and isolated API regression exercised rejected writes. No financial change was saved in the native checks.

The final Android expiry follow-up passed. The operator signed in under the approved temporary 300-second JWT lifetime, entered an unsaved expense draft and backgrounded the app. The helper revoked that identity’s sessions, waited for genuine expiry plus API tolerance, received 401/no-store on both financial probes, rejected refresh, and verified fresh sign-in with identical financial snapshots. The agent foregrounded the existing Android task; the operator confirmed sign-in appeared and the draft was gone. No native financial write was submitted. The JWT lifetime was restored to 3600 and verified after reload before the wait completed; email expiry stayed at 3600. Opening the earlier genuinely expired email link on Android also produced the safe recovery error while signed out.
