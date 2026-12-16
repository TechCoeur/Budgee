# Budgee Signature — by TechCoeur

Approved implementation scope from “Recommend Email Design”, 5 December 2026. Baseline: `main` at `d10cfe1`. Original references under `docs/reference/` and `docs/design/` are preserved. Financial domain logic, API contracts, database schema, consent, authentication state transitions and delivery schedules are unchanged.

## Architecture and decisions

The application is Flutter/Riverpod with an ASP.NET Core .NET 10 API and Supabase Auth/PostgreSQL. Existing API email delivery is limited to sign-in codes (`ILoginCodeSender`, SMTP or Gmail API). Supabase independently sends signup confirmation and password recovery emails. Scheduled financial notifications use FCM; weekly reports and milestones already have domain services and screens. No AI generation/email delivery pipeline was found.

The app now shares Poppins headings and Inter body text, bundled locally with their SIL Open Font Licenses, and Inter/Arial/sans-serif fallbacks for heading glyphs missing from Poppins. Fonts come from the [Google Fonts Poppins sources](https://github.com/google/fonts/tree/main/ofl/poppins) and [Inter sources](https://github.com/google/fonts/tree/main/ofl/inter); no font service is called at runtime. `core/theme.dart` defines both light and dark themes. The app follows the device appearance. Cards, navigation, fields, dialogs, money summaries, financial status text, authentication, reports, milestones, About and the More footer use semantic colors. A dark solid-teal money hero retains white text. Status labels/icons remain present; color alone does not carry financial meaning.

| Brand color | Value | Use |
|---|---|---|
| Deep teal | `#07574F` | Light primary actions, headings, money hero |
| Growth green | `#87BFA5` | Secondary brand accent and email divider |
| Soft sage | `#EFF6F1` | Containers, email summaries/background |
| Coral | `#FF7865` | Encouragement accent; never body text on white |
| TechCoeur red | `#A4120C` | Parent brand signature |
| Warm white | `#FAFCFA` | Light app/email surface |

Dark surfaces use `#101E1B` / `#192A25`, primary text uses `#A4D9C0`, muted text `#B4C8BD`. Semantic errors and warnings use contrast-safe variants separate from parent branding. Light error is `#B3261E`; income text is darker than growth green. TechCoeur text lightens in dark mode while its original logo remains untouched.

`BudgeeBrand` pairs the original symbol with accessible live “budgee.” text. `TechCoeurSignature` keeps the parent identity subordinate. Both wrap for enlarged text. Authentication/setup and More display “A little better with every payday.”; About identifies TechCoeur. Existing app icons and original legacy full-wordmark files are preserved. PWA page/manifest colors match the shared palette; the page background follows dark appearance during startup.

## Original assets

The historical `/mnt/data/TechCoeur.png` and `/mnt/data/budgee-symbol.png` paths do not exist on this machine. Both **original attachments were recovered from the referenced chat**, inspected and copied byte-for-byte. The existing mobile Budgee symbol already matched the uploaded original. No logos were redrawn, recolored, cropped or regenerated.

| File | SHA-256 |
|---|---|
| `budgee-symbol.png` | `8311b6054c318143b8f9dfec69b92dc71cfe189f667d90bafa047ad402a380a6` |
| `TechCoeur.png` | `fce4d95de306b6417c817988976ee8380e227b0eba99b6a2fdbd303ec52e3453` |

App copies are in `mobile/budgee_app/assets/brand/`; identical API copies are embedded from `backend/Budgee.Api/Emails/Assets/`. The TechCoeur image keeps its original white canvas, including in dark mode.

## Reusable emails and integration boundary

`BudgeeEmailLayout.html` is the master 600px layout: presentation tables, inline baseline styles, Outlook fixed-width conditional wrapper, mobile padding and optional dark-mode CSS. Poppins/Inter font stacks fall back to Arial/Helvetica. Essential content does not depend on web fonts, CSS media queries, images or rounded corners. `BudgeeEmailRenderer` HTML-encodes all dynamic text in one pass, accepts only absolute HTTPS links without credentials, and produces a plain-text alternative. `BudgeeEmailContent` accepts already-formatted verified summary rows, optional encouragement and optional action/privacy/help/preferences links. No destinations, user preferences, financial data or totals are fabricated by the renderer. Default copy is English; `Culture` sets the language metadata. Full translated copy and locale-specific money formatting remain caller responsibilities; the app remains PHP/Asia-Manila.

| Variant | What this change supplies | Delivery |
|---|---|---|
| Payday | Projection-aware copy and optional summary/action | Template only; no email worker |
| Reminder | Generic upcoming-commitment copy | Template only; existing FCM path unchanged |
| Payment confirmation | Explicit app-record acknowledgment, not a bank receipt | Template only; no payment email hook |
| Overdue | Supportive review wording | Template only; no email worker |
| Weekly report | Availability wording, confirmed/projection distinction | Template only; existing report/FCM path unchanged |
| AI insight | Optional caller-supplied suggestion, user-controlled decision | Template only; no AI service added |
| Milestone | Verified-record progress wording | Template only; existing milestones unchanged |
| Welcome | Shared brand layout; confirmation export included | Supabase installation still required |
| Security | Validated six-digit code, expiry and account-safety warning | Connected to existing SMTP and Gmail sign-in-code senders |
| Password recovery | Additional security variant using the same layout | Supabase export; installation still required |

Both existing API senders now include text/plain, text/html and original PNGs referenced by matching Content-IDs. Inline assets avoid a new public hosting requirement for sign-in codes. Gmail uses multipart/alternative with nested multipart/related; SMTP uses an HTML AlternateView and LinkedResources. Transport configuration, rate limits, authentication, code lifetime and resend behavior are preserved. No real emails were sent during implementation/testing.

Financial email templates default to generic copy with no balance/creditor information. Future delivery callers must enforce existing consent, deletion/suppression rules, ownership, verified facts and deduplication before rendering or sending. No financial email subscriptions or preference endpoints were introduced. Optional footer links render only when callers provide real destinations.

## Supabase setup, separate from code deployment

`emails/supabase/confirmation.html` and `recovery.html` are generated from the shared renderer and tested for drift. They preserve Supabase's `{{ .ConfirmationURL }}` variable rather than rebuilding its signed link or changing redirect behavior. The [official Supabase email template documentation](https://supabase.com/docs/guides/auth/auth-email-templates) describes this variable and provider-managed template installation.

Update (BG-58): the PWA now hosts the two original PNG files at `https://budgeeapp.techcoeur.com/email/`, and both exports use that origin. See [BG-58](bg-58-branded-recovery-email.md) for installation steps. Verify image access without authentication. Configure the corresponding signup-confirmation/recovery subjects in Supabase; preserve the existing Site URL, allowed callbacks and SMTP settings. Install the reviewed HTML in the correct development/staging project first. These exports have **not** been installed remotely and the placeholder origin is intentionally unusable. A disposable-account/provider rendering and recovery-flow check remains a release gate; do not paste live signed links or codes into evidence.

Regenerate after changing the master layout (from repository root, after locked restore):

```sh
BUDGEE_SUPABASE_EXPORT_DIR="$PWD/emails/supabase" \
  dotnet test backend/Budgee.Tests -c Release --no-restore \
  --filter 'FullyQualifiedName~EmailTemplateTests.ProviderExportsPreserveConfirmationUrlAndShareTheSameLayout'
```

The generated copyright year is fixed for these provider exports; regenerate for the installation year. API emails use the existing injected clock.

## Review and validation

Run `bash scripts/preview-emails.sh` to render all variants into ignored `artifacts/email-preview/` with synthetic data and local original images. Open the HTML locally, or serve that folder on loopback. This command invokes no mail provider. Preview action URLs use the reserved `example.test` domain and are not production links.

Automated email coverage verifies dynamic HTML escaping, safe links, security-code validation, shared provider exports, matching original inline resources and Gmail multipart alternatives with mocked HTTP. Flutter coverage verifies light/dark text-role contrast at WCAG AA, narrow enlarged-text sign-in, existing financial/auth flows and the installation guide. Browser preview checks do not establish actual Gmail/Outlook/Apple Mail compatibility; those clients still require provider/device checks with disposable recipients in a separately authorized delivery task.

See [validation evidence](budgee-signature-validation.md) for exact results and remaining blockers.

## Existing Jira work, no duplicate tickets

Searched BG across branding, email, theme and notification terms, including completed tickets; also searched summaries for branding, Signature, email template and design system. No dedicated Signature/email-template ticket was found. No Jira tickets or comments were created and no statuses changed.

Related work: [BG-31](https://techcoeur.atlassian.net/browse/BG-31) accessibility/design, [BG-10](https://techcoeur.atlassian.net/browse/BG-10) authentication, [BG-33](https://techcoeur.atlassian.net/browse/BG-33) jobs, [BG-34](https://techcoeur.atlassian.net/browse/BG-34) FCM, [BG-35](https://techcoeur.atlassian.net/browse/BG-35) reports, [BG-38](https://techcoeur.atlassian.net/browse/BG-38) milestones. [BG-54](https://techcoeur.atlassian.net/browse/BG-54) remains open for SPF/DKIM/DMARC and inbox placement; HTML branding does not resolve deliverability.

The review branch uses `design/budgee-signature`: the current PWA workflow deploys non-PR pushes to `feat/**` when configured, so this avoids an incidental deployment trigger. Pull-request runs can build/test artifacts; no deployment or merge is part of this change.
