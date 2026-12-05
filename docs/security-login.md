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
