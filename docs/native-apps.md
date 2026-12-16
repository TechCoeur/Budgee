# Native iOS and Android apps

The native apps are the same Flutter app as the PWA (`mobile/budgee_app`), built for iOS and Android. This page records the store identity and how release builds are signed and configured.

## Identity

| | Android | iOS |
|---|---|---|
| App ID | `com.techcoeur.budgee` | `com.techcoeur.budgee` |
| Display name | Budgee | Budgee |
| Sign-in return link | `com.techcoeur.budgee://auth-callback` | same |

The app ID becomes permanent once the first build is uploaded to Google Play or registered in App Store Connect. The Android Kotlin `namespace` stays `com.techcoeur.budgee_app`; it is internal and does not need to match.

Icons and splash screens are generated from `assets/brand/budgee-symbol.png` on Warm Ivory `#FFFCF6`. The original logo file is not modified.

## Configuration

Release builds need the same three values as the PWA build, passed at build time:

```sh
flutter build appbundle --release --dart-define-from-file=config/staging.json
flutter build ipa --release --dart-define-from-file=config/staging.json
```

`config/example.json` shows the keys. The Supabase publishable key is not a secret, but keep real config files out of git.

Native requests send no `Origin` header, so the API's CORS list does not need a change for the apps.

## Supabase

Add `com.techcoeur.budgee://auth-callback` to Authentication > URL Configuration > Redirect URLs, next to the PWA's `https://budgeeapp.techcoeur.com/auth-callback`. Without it, sign-up confirmation and password reset links opened on a phone cannot return to the app.

## Android signing

Create an upload key once and keep it outside the repository:

```sh
keytool -genkey -v -keystore ~/budgee-upload.jks -keyalg RSA -keysize 2048 -validity 10000 -alias upload
```

Then create `mobile/budgee_app/android/key.properties` (ignored by git):

```properties
storeFile=/absolute/path/to/budgee-upload.jks
storePassword=...
keyAlias=upload
keyPassword=...
```

In CI, the same values can come from `BUDGEE_UPLOAD_STORE_FILE`, `BUDGEE_UPLOAD_STORE_PASSWORD`, `BUDGEE_UPLOAD_KEY_ALIAS` and `BUDGEE_UPLOAD_KEY_PASSWORD`. Without them the release build is unsigned, which is what the `Native build verification` workflow checks. Use Play App Signing so Google holds the app signing key and a lost upload key can be reset.

## iOS signing

Signing needs an Apple Developer Program membership. Register the bundle ID `com.techcoeur.budgee`, set the team in Xcode (Runner > Signing & Capabilities), then `flutter build ipa` and upload with Xcode or Transporter.
