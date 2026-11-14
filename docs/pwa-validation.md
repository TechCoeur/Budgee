# Budgee PWA preview

The Flutter app now has web platform scaffolding and Budgee install metadata. A release web build passed locally with Flutter 3.47.7 from the current `main` code. It is a build check only; it does not validate browser authentication, API access, or an installed iPhone experience.

The PWA preview workflow builds pull requests and publishes branch pushes to GitHub Pages. The first publish requires GitHub Pages to use **GitHub Actions** as its build/deployment source. Once enabled and the branch workflow succeeds, its deployment URL appears in the workflow run summary. Open it in Safari over HTTPS, sign in using a synthetic account and reachable HTTPS API, then use Share → Add to Home Screen. No Apple Developer membership is required for this Safari PWA path.

Financial actions require a network connection. Configure the deployed build with public API/Supabase settings only; never include service-role keys or database credentials in web assets. Browser storage has a different threat and persistence model from iOS Keychain, so do not represent browser session persistence as equivalent to native secure storage. Use a test account and avoid shared/public devices.

The current generated install icons remain Flutter template icons and should be replaced with approved Budgee artwork before public release. Browser sign-in, recovery deep links, session persistence, responsive phone layout, API CORS and storage quotas still need end-to-end testing. The CI build has no live account or production API configuration.
