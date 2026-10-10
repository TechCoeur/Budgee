# Budgee mobile

Flutter/Dart with Riverpod, Supabase email/password authentication, native secure session storage, and the Budgee financial API. Uses the supplied Budgee logos, Nunito font and Figma palette.

Follow the monorepo [development guide](../../docs/development.md) for prerequisites and configuration. Copy `config/example.json` to ignored `config/local.json`, then run:

```sh
flutter pub get --enforce-lockfile
dart format --output=none --set-exit-if-changed lib test
flutter analyze
flutter test
flutter run --dart-define-from-file=config/local.json
```

Only a Supabase publishable key belongs in mobile configuration. Financial writes require an online API connection; there is no offline financial cache or mutation queue. Missing configuration opens a safe setup-pending screen.

See [coverage](../../docs/requirements-coverage.md) and [validation](../../docs/validation.md) for implemented flows, remaining work and native build limitations.
