# Budgee mobile

Flutter/Dart with Riverpod, Supabase email/password authentication, native secure session storage, and the Budgee financial API. Uses the supplied Budgee logos, Nunito font and Figma palette.

Follow the monorepo [development guide](../../docs/development.md) for prerequisites and configuration. Copy `config/example.json` to ignored `config/local.json`, then run:

```sh
flutter pub get --enforce-lockfile
dart format --output=none --set-exit-if-changed lib test integration_test
flutter analyze
flutter test
flutter run --dart-define-from-file=config/local.json
```

Only a Supabase publishable key belongs in mobile configuration. Financial writes require an online API connection; there is no offline financial cache or mutation queue. Missing configuration opens a safe setup-pending screen.

See [coverage](../../docs/requirements-coverage.md) and [validation](../../docs/validation.md) for implemented flows, remaining work and native build limitations.

Password reset uses the exact native callback `com.techcoeur.budgee://auth-callback`. Add it to the development Supabase Redirect URLs before testing email confirmation/recovery; open recovery email on the same device that requested it. PKCE verifiers and sessions use native secure storage. A rejected session returns to sign-in without automatically retrying a financial write. [BG-10 validation](../../docs/bg-10-validation.md) includes provider setup, native storage test commands, acceptance evidence and outstanding checks.
