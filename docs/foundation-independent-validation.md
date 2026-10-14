# Independent foundation validation

Audit date: October 10, 2026 (Asia/Manila). Source baseline: `bdd5d47` on `feat/validate-foundation`, extending `af1ecc5` on `feat/mvp-foundation`. Audit changes are isolated on `feat/independent-foundation-audit`.

See [native toolchain validation](native-toolchain-validation.md) for subsequent SDK repairs. The failures below describe the audit environment before those repairs.

The supplied Requirements and Gherkin were read before implementation inspection. The contract is release 1 foundation validation against technical specification §§3, 11 and 13: preserve the approved stack/references, reproduce locked verification commands, document boundaries/setup/assumptions/outstanding coverage, and avoid claiming the entire MVP is complete. No child-ticket prerequisite applies.

This audit used a new Git worktree with a clean tracked tree and no generated application build files or local mobile/backend configuration. SDKs and package/Docker caches were reused as documented prerequisites; this is not a cold-cache installation test. All database activity was against disposable PostgreSQL 17 containers. Tokens/identities and financial records were generated fixtures. No production records, real Supabase credentials or live Render service were used.

## Pass/fail/blocked matrix

PASS means this audit executed or directly verified the stated check. FAIL means an executed command/assertion failed. BLOCKED means the environment/provider evidence needed for a claim was unavailable; it is not a passing result.

| Check | Result | Actual evidence |
|---|---|---|
| Gherkin: Reproduce a clean checkout | PASS, local | Untouched `bdd5d47` checkout: locked restores, Release build with 0 warnings/errors, 35 backend tests and 10 Flutter tests passed; formatter/analyzer clean; Docker image built and smoke passed |
| Gherkin: Preserve source requirements | PASS | BRD, technical specification and Figma are byte-identical to `af1ecc5`; stack reconciliation is separate in architecture/coverage docs |
| Module boundaries/setup/online-first/PHP/Asia/Manila | PASS, documentation inspection | Five solution projects; Domain has no I/O packages; Application references Domain; Infrastructure implements EF/Npgsql storage; API supplies verified identity. Architecture/setup/coverage documents state centavos, local calendar dates, UTC audit instants and release limitations |
| Added transaction/financial edge coverage | PASS, local | Final expanded suite: 37 backend tests, 0 failed/skipped; failed debt payment preserves all records; injected database failure rolls back an already persisted cash change, payment, audit and receipt |
| Added UI recovery coverage | PASS, local | Final expanded suite: 11 Flutter tests; terminal forecast error has no displayed balance, Retry reloads ₱7,000.00 spendable and ₱30,000.00 confirmed amounts |
| Default PATH without documented SDK setup | FAIL, prerequisite | Backend command exited 145: compatible SDK not found; default .NET tops out at 9.0.305, project requests 10.0.401. Flutter/Dart are absent from default PATH. Configured SDK paths resolved local automated checks |
| Android debug build | FAIL, tooling | Exit 1: `No Android SDK found` |
| iOS simulator debug build | FAIL, tooling | Exit 1: `No Xcode build settings have been found`; doctor reports missing iOS simulator runtime and nonworking CocoaPods |
| Native device/Keystore/Keychain checks | BLOCKED | No usable native target/toolchain in this audit; widget/mocked secure-storage tests do not establish device behavior |
| Remote GitHub CI | BLOCKED for verification | No Actions run result retrieved. `gh` is absent and this session has no usable GitHub Actions connector. Git SSH access proves repository access only |
| Real Supabase Auth/JWKS/session pooler | BLOCKED | No development provider environment supplied or exercised; tests use real bearer validation with test RSA keys, not live key discovery/rotation |
| Render/production readiness | BLOCKED | No deployment, release signing, production TLS, backup/restore, rollback or production load test performed |

The two supplied scenarios pass locally. Native/provider/deployment checks are separate limitations, not additional invented acceptance scenarios. This report does not certify the full MVP or production readiness.

## Scenario-to-coverage mapping

| Scenario/outcome | Automated coverage or documented check | Assertion boundary |
|---|---|---|
| Clean checkout: solution builds with locked dependencies | `scripts/validate-foundation.sh`; `--locked-mode` NuGet restore and `--enforce-lockfile` Flutter restore | No lockfile changes; Release build 0 warnings/errors; all test stages executed |
| Clean checkout: financial calculations | `ForecastTests.BrdExampleHasSevenThousandPesosSafeToSpend`, expected-income/reservation/shortage/order/determinism cases; recurrence tests | 700,000 centavos spendable in BRD example; expected income excluded from current cash; reservations deducted once; earlier shortages retained; leap/month-end dates checked |
| Clean checkout: persistence/idempotency | `ApiTests.ConcurrentRetriesRecordExactlyOnePaymentAndAudit`, `IncomeConfirmationIsIdempotentAndChangesConfirmedCashOnce`, `FoundationTests.ReapplyingMigrationsPreservesFinancialRecordsAndRetryReceipts` | Cash 95,000, reservation 5,000 and safe-to-spend 90,000 after concurrent retries; one payment/audit; unchanged records after migrations; same receipt on replay; UTC payment instant |
| Clean checkout: ownership/security | `CrossUserReadsWritesAndForeignKeysAreRejected`, `OpeningSetupDerivesOwnerAndPreferencesFromSession`, invalid JWT cases | Other user sees no obligations; foreign writes rejected; RLS still applies with EF filters bypassed; constrained foreign key fails; body-supplied owner cannot replace verified subject; PHP/Asia/Manila persisted |
| Clean checkout: rejected operation and transaction rollback | New `RejectedDebtPaymentPreservesCashDebtObligationAuditAndRetryKey`, `DatabaseFailureRollsBackCashPaymentAuditAndReceiptTogether` | Failed payment leaves cash/debt/obligation/audit/receipt unchanged. Expected income does not add cash until confirmed. Later valid replay succeeds once. Database CHECK failure (`23514`, `payment_amount`) rolls back cash saved earlier within the same transaction; failed key remains reusable |
| Clean checkout: Flutter analysis/UI state | Formatter/analyzer; existing branded/signed-out/shortage/dashboard tests; new `failed forecast shows retry and recovers authoritative amounts` | Login before wallet access, confirmed/spendable display amounts, shortage message and zero extra savings; retry restores authoritative fixture amounts after terminal load error |
| Clean checkout: Docker smoke evidence | `scripts/smoke-container.sh budgee-api:independent-audit` | Live=200; ready=503 before schema; unauthenticated `/api/v1/me`=401; UID=1654; ready=200 after first and second SQL application; script-owned containers/network removed |
| Preserve requirements: original source files | Automated byte comparison and SHA-256 calculation against `af1ecc5` | Exact matches below; no edits to `docs/reference` or `docs/design` |
| Preserve requirements: superseded choices explained separately | Manual inspection of README, architecture and requirements coverage | C#/.NET 10 replaces proposed TypeScript stack in implementation notes; original specification is unchanged. Calendar dates/UTC audit distinction is explained separately |

No HTTP-only success is used as the financial correctness claim. Docker smoke checks establish host/auth/readiness behavior; substantive financial outputs and persistence are asserted by the PostgreSQL-backed API/domain tests. Flutter tests use provider/HTTP fixtures and cannot prove the live client/provider interaction.

## Reference identities

| Original reference | Unchanged SHA-256 |
|---|---|
| `docs/reference/Budgee_Business_Requirements_Document.md` | `0b8e2b236808b24a0cb1edce16d62ca1f612b5c475edf8383a9bfd058b572853` |
| `docs/reference/Budgee_Technical_Specifications.md` | `3fb4078c4bedede4c18632c2593fa37a52051cb68593d7e8fae7d73872a95603` |
| `docs/design/Budgee.fig` | `9720c0756e20c973927dd5823d8ff502b6934384c46947b1906008be7ef58610` |

## Reproduction and evidence

Start from the reviewed source, with the documented SDKs installed and Docker running:

```sh
git clone --branch feat/validate-foundation git@github.com:TechCoeur/Budgee.git
cd Budgee
git checkout bdd5d47
dotnet --version
flutter --version
dart --version
docker info
mkdir -p artifacts
bash scripts/validate-foundation.sh > artifacts/baseline-validation.log 2>&1
docker build -f deploy/Dockerfile -t budgee-api:independent-audit . > artifacts/docker-build.log 2>&1
bash scripts/smoke-container.sh budgee-api:independent-audit > artifacts/container-smoke.log 2>&1
```

This reproduces the 35/10 baseline. Check out `feat/independent-foundation-audit` and run the same validation script for the additional 37/11 coverage. This audit explicitly prepended the existing .NET 10.0.401 and Flutter 3.47.7 SDK directories to PATH; no SDK was installed system-wide. The reported Dart version was 3.13.5 and Docker Desktop was 28.4.0. NuGet, Flutter and EF tool versions/lockfiles were not changed. Docker image identity is retained in `artifacts/docker-image-id.txt`; mutable base/PostgreSQL tags and cache reuse do not establish byte-for-byte image reproducibility.

Reproducible environment failures, from the repository root unless indicated:

```sh
# With this host's original PATH (no .NET 10 SDK selected): exits 145.
bash scripts/validate-foundation.sh backend

# From mobile/budgee_app, with the documented Flutter SDK on PATH:
flutter build apk --debug --no-pub
# Exit 1: No Android SDK found.
flutter build ios --simulator --debug --no-pub
# Exit 1: No Xcode build settings have been found.
flutter doctor -v
# Missing Android SDK, iOS simulator runtime, and working CocoaPods setup.
```

An initial version of the new UI test failed because its mock failed only once and then recovered through Riverpod's default automatic retry before the asserted terminal error state. The corrected fixture remains disconnected until retries exhaust and only recovers after the explicit Retry action. Production retry behavior is unchanged. This is a corrected test-fixture assumption, not a failed baseline product scenario. The default retry policy was checked in the installed locked Riverpod package and its [official retry documentation](https://riverpod.dev/docs/concepts2/retry).

All evidence was regenerated in this audit, rather than copied from earlier validation. Local, ignored artifacts retained in this checkout:

- `baseline-validation.log`: fresh baseline run, 35 backend and 10 Flutter tests.
- `expanded-validation.log`: first expanded run, 37 backend passes and one new UI fixture failure.
- `final-validation.log`: final expanded run, 37 backend and 11 Flutter passes, formatter/analyzer/model drift clean.
- `test-results/foundation.trx`: final full backend test results; `rollback-edge.trx` and `rollback-edge.log`: targeted stronger rollback case.
- `ui-retry-edge.log`: corrected targeted UI retry test pass.
- `docker-build.log`, `container-smoke.log`, `migration-review.sql`, migration application logs and image identity.
- `default-path-backend.log`, `toolchain-doctor.log`, `android-build.log`, `ios-build.log`, `native-exit-codes.txt`: actual tooling/build failures.
- `reference-integrity.json`: exact source comparison results/hashes.

Artifacts are local outputs and are not committed. Assertions/results, command lines and source identities are recorded here so the report remains reviewable without those files.

## Remaining manual/provider/device checks and risks

| Remaining verification | Documented check to perform | Claim currently supported |
|---|---|---|
| Remote CI | In GitHub Actions, select the run matching the reviewed branch commit; inspect backend/mobile job outcomes and Docker smoke output, saving the run URL and SHA | Workflow is present and corresponding local commands passed; no remote pass claimed |
| Android/iOS device | Install the missing SDK/runtime and repair platform tooling, rerun builds, then verify fresh startup, sign-in, restart/session persistence, logout/user switch, secure storage and network loss/retry on a device | Widget state and mocked secure-storage tests only |
| Supabase provider | Use a separate development project; verify real email confirmation, JWT refresh/rotation, issuer/audience, restricted-role session pooler/TLS and cross-user denial using synthetic accounts | Real bearer handler/RLS in local tests with test keys and disposable PostgreSQL only |
| Render/staging | Deploy intentionally to staging using secret configuration, reviewed migrations and restricted role; verify public TLS/live/ready, unauthenticated denial, rollback and backup/restore | Local non-root image and readiness/migration behavior only |

The app remains an online-first development foundation. Editing/reversals, principal/interest allocation, priority overrides/versioned plans, recurrence maintenance, export/deletion and other unfinished product flows remain listed in [requirements coverage](requirements-coverage.md). Specification §11's tests for unimplemented features are not fabricated. Native/provider end-to-end and broader security/performance/accessibility coverage remain open.

Remote `main` was still `ba24655` at inspection and is not the source branch assessed here; integration and generated-file cleanup remain separate work. The retained stack is Flutter/Dart/Riverpod, .NET 10 modular monolith, Supabase Auth/PostgreSQL, EF Core/Npgsql and Render. This audit changes tests and documentation only: application modules, financial API/contracts, migrations, locked dependencies, original references and existing user data are preserved.
