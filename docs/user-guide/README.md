# Budgee User Guide release

Owner: TechCoeur product and engineering. Source: `guide.md`; generated public asset: `mobile/budgee_app/web/guide/Budgee-User-Guide.pdf`.

On macOS, run `swift docs/user-guide/build.swift` from the repository root. The script uses system AppKit/CoreGraphics and bundled approved logo assets; no account or API access is needed. Commit both source and PDF. For a new edition, update the date/version in `guide.md`, `guideVersion` in `user_guide_screen.dart`, regenerate, inspect every page and verify extracted text, clickable contents, page numbers and public URL. Review each workflow with product against the deployed release and replace outdated screenshots. Use fictional data only. Check login, signed-in navigation, desktop/mobile/PWA PDF controls and browser/download fallback, including offline/error paths. Deploy the Flutter web build and verify the PDF returns `application/pdf` at `/guide/Budgee-User-Guide.pdf` from the same HTTPS origin. Static hosting must not rewrite that path to `index.html`; invalidate CDN caches when changing the guide.

Device/PWA and deployment results must be recorded separately; a local build does not establish them.
