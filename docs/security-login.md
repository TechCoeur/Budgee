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

- `Smtp__Host` = `smtp.gmail.com`, `Smtp__Port` = `587`
- `Smtp__Username` = the sender mailbox, `Smtp__Password` = a Google app password for it, `Smtp__From` = the sender address

The API refuses to start without these, and refuses `Security__MfaRequired=false` outside Development or Testing.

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
