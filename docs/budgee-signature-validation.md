# Budgee Signature validation

Date: 5 December 2026 (Asia/Manila). Baseline `d10cfe1`; isolated review branch `design/budgee-signature`. All financial inputs used in tests/previews are synthetic. No live database, real mail send, provider configuration change, merge or deployment was performed.

| Check | Result |
|---|---|
| Locked .NET restore and Release solution build | PASS, zero build warnings/errors |
| Focused email, Gmail sender and configuration tests | PASS, 28/28; mocked HTTP only |
| Complete backend test run | 128 passed, 159 failed during Docker/container setup (blocked); 287 total. Not a full pass |
| Python repository helper tests | PASS, 17/17 |
| EF pending-model-change check | PASS, no model changes |
| Flutter locked dependency restore | PASS, lockfile unchanged |
| Dart format and Flutter analysis | PASS, clean |
| Complete Flutter suite | PASS, 101/101, including existing financial/auth flows and new brand tests |
| Flutter release web build | PASS; existing WebAssembly dry-run and Cupertino font warnings remain; JavaScript web bundle built |
| Original logos | PASS, matching SHA-256 across original chat attachments, app and embedded API copies |
| Visual app review | Local screenshots inspected for light/dark sign-in and dashboard; original logos and readable status hierarchy verified |
| Browser email review | 600px desktop and 320px mobile payday preview; both original images loaded, document width matched viewport with no horizontal overflow; dark footer inspected |
| Real email-client compatibility | NOT RUN: Gmail, desktop Outlook and Apple Mail actual deliveries/rendering require disposable-recipient/provider checks |
| Supabase confirmation/recovery exports | Generated and tested against master, provider URL token preserved; NOT installed remotely |
| Native device builds/provider auth smoke | NOT RUN locally for this change; CI native build workflow remains available; no device/provider behavior claimed |

## Docker limitation

The full backend suite could not initialize disposable PostgreSQL containers: Testcontainers reported an unavailable Docker endpoint at `/var/run/docker.sock` and `/Users/techcoeur/.docker/run/docker.sock` (`Can't assign requested address`). Docker Desktop was started, but the socket remained unavailable on follow-up. The 159 fixture-setup failures are not evidence of passing financial/database regression checks. Rerun the full suite when Docker is reachable, or inspect the pull-request CI run for the exact reviewed commit. No database tests were disabled or weakened.

## Visual corrections made during review

The original Poppins fonts do not contain the peso glyph (U+20B1); bundled Inter does. Heading styles therefore include **Inter before system fallbacks**, ensuring money figures retain the peso sign on every platform. Narrow large-text review also caught an unwrappable parent-signature row; both brand signatures now wrap. The installation QR block scales down with available space. Sign-in tests exercise 320px width at 2× text, and existing guide tests exercise 320px at 1.6× text.

New light/dark tests check AA text contrast for surface text, muted text, primary actions/containers, secondary actions, errors and tertiary containers. This is targeted automated contrast evidence, not a whole-app accessibility certification.

## Reproduction and local evidence

Use the commands in `docs/development.md` for complete backend/mobile verification. Focused email regression:

```sh
dotnet restore Budgee.slnx --locked-mode
dotnet build Budgee.slnx --no-restore -c Release
dotnet test backend/Budgee.Tests --no-build -c Release \
  --filter 'FullyQualifiedName~EmailTemplateTests|FullyQualifiedName~GmailSenderTests|FullyQualifiedName~ConfigurationTests'
bash scripts/preview-emails.sh
```

Preview screenshots can be regenerated from the existing mocked widgets:

```sh
cd mobile/budgee_app
BUDGEE_BRAND_PREVIEW_DIR="$PWD/../../artifacts/brand-preview" \
BUDGEE_PREVIEW_PATH="$PWD/../../artifacts/brand-preview/dashboard.png" \
  flutter test --no-pub
```

The test harness preloads bundled fonts and original images for screenshots. Ignored outputs: `artifacts/email-preview/`, `artifacts/brand-preview/`, and `artifacts/test-results/signature.trx`. Generated SDK/build/plugin files already tracked in the baseline are excluded from this review.

## Remaining release gates

- Obtain a passing complete PostgreSQL/API regression run for the reviewed commit.
- Host the original PNGs on an approved HTTPS origin and install the reviewed Supabase exports, preserving callback configuration; validate signup and password recovery without sharing codes/signed URLs.
- Check actual MIME rendering, image blocking, links, wrapping and dark appearance in Gmail, Outlook and Apple Mail. Browser layout and structural tests cannot prove those clients render identically.
- Complete inbox placement/SPF/DKIM/DMARC under existing [BG-54](https://techcoeur.atlassian.net/browse/BG-54); no duplicate deliverability ticket was created.
- Review before merge/release. This document does not claim merge, remote configuration or deployment.
