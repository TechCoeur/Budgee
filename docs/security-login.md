# Sign-in security: email codes and the 15-day limit

Requested by Jeanne on 2026-12-05. Every sign-in needs a second factor, starting with a one-time code sent by email. A sign-in lasts at most 15 days, after which the user signs in again with password and code.

## Why the API does this, not Supabase

Supabase Auth's MFA factors are TOTP and phone only. Email codes are a first-factor login there, not a second factor ([docs](https://supabase.com/docs/guides/auth/auth-mfa)). Its session time-box needs the Pro plan ([docs](https://supabase.com/docs/guides/auth/sessions)). So the API enforces both, keyed by the JWT `session_id` claim, which stays the same across token refreshes.

## How it works

1. The user signs in with email and password through Supabase, as before.
2. The app calls `GET /api/v1/security/session`. Until the session is verified, every other `/api/v1` call returns `403 MFA_REQUIRED`.
3. The app calls `POST /api/v1/security/mfa/email/send`. The API emails a 6-digit code to the address in the JWT `email` claim.
4. The user enters it, and the app calls `POST /api/v1/security/mfa/email/verify`. The API records the session in `budgee.auth_sessions` with `ExpiresAt` = now + 15 days.
5. After `ExpiresAt`, every call returns `401 SESSION_EXPIRED`, and the app signs out. Refreshing the Supabase token does not help, because the session id stays the same. A new sign-in has a new session id and needs a new code.

## Defaults

| Setting | Value | Why |
|---|---|---|
| Code | 6 digits, random | Standard; one in a million per guess |
| Code lifetime | 10 minutes, one use | Long enough for slow mail, short enough to limit exposure |
| Wrong tries per code | 5, then the code stops working | Caps guessing at 5 in a million per code |
| Resend | 60 seconds apart, at most 5 codes per hour per user | Stops email flooding and guessing via fresh codes |
| Code storage | HMAC-SHA256 with a random per-code salt | No code is stored in readable form |
| Session limit | 15 days from the code, hard cap | Refresh never extends it |
| Sender | Google Workspace SMTP (same sender as Supabase mail) | Jeanne's choice, 2026-12-05 |

Email addresses, codes and SMTP errors are never logged.

## Adding another method later

`auth_sessions.Factor` and `mfa_challenges.Factor` name the method (`email` today), with a CHECK constraint to widen. A new method needs its own send/verify endpoints under `/api/v1/security/mfa/<method>/` and, for codes, an `ILoginCodeSender`. Authenticator apps could instead use Supabase's TOTP factor and accept `aal2` sessions.

## Deploy settings (Render)

Render's free web services block outbound SMTP ports 25, 465 and 587 ([Render changelog](https://render.com/changelog/free-web-services-will-no-longer-allow-outbound-traffic-to-smtp-ports)), so production sends through the Gmail API over HTTPS with the same Google Workspace mailbox. The SMTP sender stays available for paid hosts (`Mail__Provider=smtp`).

| Variable | Value |
|---|---|
| `Mail__Provider` | `gmail` |
| `Gmail__ClientId`, `Gmail__ClientSecret` | The OAuth client from step 5 below |
| `Gmail__RefreshToken` | From step 6 below |
| `Gmail__From` | The sender mailbox address (or a verified "Send mail as" alias of it) |
| `Gmail__FromName` | Optional, default `Budgee` |

### One-time Google setup (signed in with the Workspace account)

1. In [Google Cloud console](https://console.cloud.google.com/), create a project (for example "Budgee") inside the techcoeur.com organization.
2. APIs & Services > Library > **Gmail API** > Enable.
3. Google Auth Platform > Audience: choose **Internal**. Internal apps only serve the Workspace's own users, and their refresh tokens do not expire after 7 days the way External "Testing" apps do.
4. Google Auth Platform > Data access: add the scope `https://www.googleapis.com/auth/gmail.send` (send only; Budgee cannot read mail).
5. Google Auth Platform > Clients > Create client > **Web application**. Add the authorized redirect URI `https://developers.google.com/oauthplayground`. Copy the client ID and secret.
6. Open the [OAuth 2.0 Playground](https://developers.google.com/oauthplayground). Gear icon > tick "Use your own OAuth credentials" and paste the ID and secret. In step 1, type `https://www.googleapis.com/auth/gmail.send`, click Authorize APIs and sign in as the **sender mailbox**. In step 2, click "Exchange authorization code for tokens" and copy the refresh token.
7. Put the values in Render, deploy, and sign in to test. Remove the `Smtp__*` values.

A Workspace admin step is only needed if Google Admin > Security > API controls restricts apps; then mark this app as Trusted. The refresh token stops working if the sender mailbox's password changes or its access is revoked: repeat step 6 and update `Gmail__RefreshToken`.

Failures are logged as `Login code delivery failed: GmailApiException, status token HTTP 400` (bad client or revoked refresh token) or `send HTTP 403` (scope missing or `Gmail__From` not allowed for that mailbox), without addresses, codes or Google's response body.

Delivery to iCloud depends on BG-54 (SPF, DKIM and DMARC for the sending domain).

## App PIN (optional)

Offered once after the first verified sign-in ("Add a PIN?" with "Not now"), and any time from More > App PIN.

| Setting | Value | Why |
|---|---|---|
| PIN | 6 digits, not all the same, not a straight run like 123456 | Stronger than 4 digits, still quick |
| Storage | Server side, PBKDF2-SHA256 (100,000 rounds, random salt), one PIN per account | A copied phone or browser profile cannot guess it offline |
| When asked | Every app launch or page reload, and after 5 minutes in the background | "Every time they open the app" |
| Wrong PINs | 5 in a row signs the user out on every device | They sign in again with password and email code |
| Forgot PIN | Signs out on every device and turns the PIN off; after the next sign-in, "Add a PIN?" is shown again | Turning it off alone would unlock other devices |
| Change or turn off | Needs the app to be unlocked (PIN or a fresh email code) | |

How it is enforced: a correct PIN (or a fresh email code) returns an unlock token. The app keeps it in memory only and sends it as `X-Budgee-Unlock`. The API stores its SHA-256 on the session row and answers `423 PIN_REQUIRED` without it, so the PIN cannot be skipped by editing the app. Each unlock replaces the previous token.

Endpoints: `POST /api/v1/security/pin` (set or change), `/pin/verify`, `/pin/remove`, `/pin/skip`, `/pin/forgot`. `GET /api/v1/security/session` returns `pin.set`, `pin.unlocked` and `pin.promptPending`.
