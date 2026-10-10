# Foundation validation

Validated locally on October 10, 2026. No production database, Supabase project or Render service was configured or deployed.

- .NET 10 solution restores with locked dependencies and builds without warnings.
- All 28 backend tests pass, including actual PostgreSQL 17 migrations, restricted runtime-role access, tenant isolation, JWT rejection, concurrent idempotent payments and financial forecast rules.
- All nine Flutter tests pass. Flutter analysis reports no issues.
- The Docker image builds. Container smoke checks confirm liveness returns 200, a protected route returns 401 without authentication, and the process uses a non-root user.

Native build checks remain incomplete. The local Xcode installation expects CoreSimulator 1051.55.0, while the installed service is 1051.50.0; the iOS simulator build cannot find an available destination. Android needs a supported Java installation (17–25) and configured SDK before native validation. Native secure storage, email confirmation, session refresh and the real Supabase signing-key flow still need device/provider integration testing.

GitHub CI runs the same backend and Flutter checks plus the Docker build. A local pass does not establish that a remote CI run, store signing or deployment has succeeded. See [requirements coverage](requirements-coverage.md) for the unfinished product flows.

To regenerate a sample dashboard image with the real bundled font:

```sh
cd mobile/budgee_app
BUDGEE_PREVIEW_PATH="$PWD/../../artifacts/budgee-home.png" flutter test test/widget_test.dart --plain-name 'dashboard separates confirmed cash, spendable cash and expected income'
```

The image uses test fixtures, not a connected financial account. Generated artifacts are ignored by Git.
