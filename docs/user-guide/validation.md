# BG-61 validation (6 December 2026)

| Acceptance scenario / check | Evidence | State |
| --- | --- | --- |
| Public sign-in entry and authenticated More entry | Code review; Flutter analysis and release web build | Implemented, live browser check pending |
| PDF available without session | Packaged in `web/guide`; local build output includes asset | Deployment/public HTTP check pending |
| Mobile installed PWA scroll, zoom, return | Browser fallback included | iOS and Android device evidence pending |
| Download, open in browser, missing file/network recovery | Buttons, HEAD content type check, retry guidance | Live failure and browser checks pending |
| Version, branding, content accuracy and privacy | 12-page A4 PDF; embedded Poppins/Inter; selectable text, clickable contents links; source guardrail tests | Screenshots from released app and product review pending; PDF is not tagged |
| Flutter static analysis | `flutter analyze --no-pub` with writable SDK/XDG configuration | Pass, zero issues |
| Flutter release web build | `flutter build web --release --no-pub` | Pass; output includes guide PDF |
| Flutter widget regression | `flutter test --no-pub` | Blocked: sandbox denies 127.0.0.1 test server socket; 0 tests executed |
| .NET regression | `dotnet test Budgee.slnx --no-restore --configuration Release` | Blocked: MSBuild named pipe socket permission denied |
| Guide asset guardrails | `python3 -m unittest scripts.tests.test_user_guide` | Pass, 2 tests |
| GitHub CI, PR/merge, deployment | Requires published branch | Pending |

The Render staging URL `https://budgee-des7.onrender.com/` returned a browser HTTP response failure during this session. No signed-in account data or live screenshots were captured. Do not close BG-61 until the deployed URL, current workflow screenshots, session continuity, browser/device PWA controls and all required CI checks are verified.
