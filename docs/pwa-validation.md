# Budgee PWA preview

The Flutter app now has web platform scaffolding and Budgee install metadata. A release web build passed locally with Flutter 3.47.7 from the current `main` code. It is a build check only; it does not validate browser authentication, API access, or an installed iPhone experience.

The PWA preview workflow builds pull requests and saves the static bundle as a seven-day GitHub Actions artifact. When Cloudflare Pages is configured, non-PR branch pushes deploy that bundle through Wrangler; Cloudflare creates branch preview deployments, while `main` is the production branch. Create a Cloudflare Pages project using Direct Upload, then add these repository settings:

* Actions secret `BUDGEE_API_TOKEN`, restricted to Cloudflare Pages Edit.
* Actions secret `BUDGEE_ACCOUNT_ID`.
* Actions variable `BUDGEE_PAGES_PROJECT`, matching the Pages project name.
* Actions variables `BUDGEE_API_BASE_URL` (public HTTPS Budgee API origin), `BUDGEE_SUPABASE_URL` (HTTPS Supabase project URL), and `BUDGEE_SUPABASE_PUBLISHABLE_KEY` (the `sb_publishable_...` client key).

Until these are configured, builds remain successful and deployment is skipped. Cloudflare issues an HTTPS preview URL after deployment. Open it in Safari, sign in using a synthetic account and reachable HTTPS API, then use Share → Add to Home Screen. No Apple Developer membership is required for this Safari PWA path. Cloudflare recommends storing the API token as a secret and deploying prebuilt assets through Wrangler in CI: https://developers.cloudflare.com/pages/how-to/use-direct-upload-with-continuous-integration/.

Financial actions require a network connection. Configure the deployed build with public API/Supabase settings only; never include service-role keys or database credentials in web assets. Browser storage has a different threat and persistence model from iOS Keychain, so do not represent browser session persistence as equivalent to native secure storage. Use a test account and avoid shared/public devices.

The web workflow injects these three public settings as Dart compile-time defines. They are bundled into the public JavaScript; only the Supabase publishable key belongs here. Ensure the API's CORS policy allows the deployed `*.pages.dev` origin (and any approved custom domain), otherwise browser requests will be blocked even when app setup is complete.

The current generated install icons remain Flutter template icons and should be replaced with approved Budgee artwork before public release. Browser sign-in, recovery deep links, session persistence, responsive phone layout, API CORS and storage quotas still need end-to-end testing. The CI build has no live account or production API configuration.

The Cloudflare Pages project was initially populated from a stale Flutter template build. Rebuild from the current branch with `flutter pub get --enforce-lockfile && flutter build web --release`, then deploy the contents of `mobile/budgee_app/build/web`. Verify the published page title is `Budgee` and manifest theme color is `#28584F` before iPhone testing.

For web signup and password recovery, add the deployed preview's exact HTTPS callback URL under Supabase Authentication → URL Configuration → Redirect URLs, for example `https://05478973.budgee-1be.pages.dev/auth-callback`. Keep the native `com.techcoeur.budgee://auth-callback` entry for native builds. Each new Cloudflare preview hostname needs an allowed redirect (or an appropriately scoped preview wildcard). A password reset request returning HTTP 200 means Supabase accepted it, not that the recipient received the email. Check Auth logs and the configured mail provider for delivery; Budgee deliberately displays the same reset notice for account existence and provider failures.
