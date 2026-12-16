# BG-60: password recovery link from Gmail on iPhone

## Root cause

The app used Supabase's PKCE flow for recovery. `resetPasswordForEmail` stores a one-time *code verifier* in the storage of the browser context that asked for the email, and the emailed link (`{{ .ConfirmationURL }}`) returns to `/auth-callback?code=…`, where the SDK must find that same verifier to exchange the code.

On iPhone each of these is a separate storage context: the installed home-screen PWA, Safari, and the Gmail in-app browser. A reset requested in the installed PWA (or in Safari) and opened from Gmail lands in a context with no verifier, so `exchangeCodeForSession` throws `Code verifier could not be found in local storage.` The app's auth error handler showed that as the generic "Could not verify your session or recovery link…" (IMG_0459). An expired link (default lifetime 1 hour; the screenshots are hours apart) produced the same generic text, so the two causes could not be told apart.

The Supabase `/verify` link is also consumed on the first GET, so an email link scanner could spend it before the user taps.

## Fix

- The recovery email links to the app's own callback with the token hash: `{{ .RedirectTo }}?token_hash={{ .TokenHash }}&type=recovery` (Supabase's documented token-hash flow). `RedirectTo` is the app's `…/auth-callback`, validated by Supabase against the redirect allow list.
- The app recognises only that exact shape (`recoveryTokenHash`), removes it from the address bar at once, and shows **Reset your password → Continue**. Nothing is sent until the tap, so scanners cannot use the link. On Continue it calls `verifyOTP(type: recovery, tokenHash)`; this needs no verifier, so it works in whichever browser opens the link.
- Success opens the existing new-password form (12+ characters, server password policy unchanged), updates the password, signs the recovery session out and asks the user to sign in with the new password.
- Expired, used or invalid links: no session, no password change, and the sign-in screen explains how to request a new link. A network failure keeps the link so Continue can be retried. Provider messages and tokens are never shown or logged.
- Old-style `?code=` links still work in the same browser, and a missing verifier now says the link was opened in a different browser or app.

## Deployment prerequisites (Supabase, Staging-Budgee)

The code change is deployed with the PWA. The link format only changes once the **Reset Password** email template in Supabase (Authentication → Email Templates) is replaced with `emails/supabase/recovery.html` (with the BG-58 asset host). Until then emails keep the old PKCE link, which only works in the same browser.

Keep in Authentication → URL Configuration: Site URL `https://budgeeapp.techcoeur.com` and redirect `https://budgeeapp.techcoeur.com/auth-callback`. If the redirect is not allowed, `RedirectTo` falls back to the Site URL and the link would land on `/` instead of `/auth-callback`.

Rollback: paste the previous template (link `{{ .ConfirmationURL }}`); the app still accepts PKCE `?code=` links.

## Test evidence

Automated (Flutter `test/authentication_test.dart`): exact token-hash shape accepted only on the app's own origin and never passed to the SDK; fresh link in a browser with no PKCE verifier verifies on tap, opens recovery, updates the password and signs out; nothing is sent before the tap; a used token cannot be reused; expired/used link (403 `otp_expired`) gives no session and no password change; offline tap keeps the link for retry; missing-verifier message. Backend `EmailTemplateTests` checks the exported template link.

Still required before closing (cannot be run from the cloud build environment): disposable-account reset on iPhone from the installed PWA via Gmail, old password rejected, new password accepted, expired/reused link, Android and desktop.
