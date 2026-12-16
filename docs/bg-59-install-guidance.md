# BG-59: contextual install guidance on sign-in

Before this fix, "Use Budgee on your phone" (BG-50) appeared on every web sign-in. That included the installed Home Screen app on a phone, where a QR code for "your phone" is misleading.

The sign-in screen now decides from `installContextProvider` (`lib/features/install/install_context.dart`):

| Where Budgee runs | Shown |
|---|---|
| Installed (standalone PWA or native build) | Nothing |
| Phone or tablet browser | "Add Budgee to your Home Screen": Safari and Chrome steps, no QR code |
| Desktop browser | "Use Budgee on your phone": QR code and stable URL `https://budgeeapp.techcoeur.com/` (unchanged) |

Detection (web): `navigator.standalone` (iOS Safari) or the `display-mode` media query (`standalone`, `fullscreen`, `minimal-ui`, `window-controls-overlay`) means installed. Otherwise the user agent decides. iPhone, iPad, iPod and Android count as mobile, and so does a touch-capable "Macintosh", which is how iPadOS Safari reports itself. Everything else counts as desktop. If detection throws, Budgee falls back to desktop guidance. Every guide says it adds the web app and is not an App Store or Google Play app. Authentication behaviour is unchanged.

Tests: `test/install_guide_test.dart` covers the installed, phone-browser and desktop cases and browser classification.

Still needed on real devices: iOS Safari and Home Screen app, Android Chrome and installed app, desktop and a narrow desktop window.
