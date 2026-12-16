# BG-58: branded password recovery email

## Root cause

The approved Budgee Signature templates (PR #41, `emails/supabase/recovery.html`) were never installed in Supabase. Supabase still sends its default "Reset your password" template. The export also could not be installed as-is: its logos pointed at the intentionally unusable placeholder `https://replace-with-your-asset-host.example/brand/`, and no public HTTPS host existed for the two original PNGs.

## Fix (repository)

- The two original logos are served by the PWA itself: `mobile/budgee_app/web/email/budgee-symbol.png` and `TechCoeur.png`. After the main-branch deploy they are at `https://budgeeapp.techcoeur.com/email/…`. They are byte-for-byte copies of the API's embedded originals; a test enforces this.
- `emails/supabase/recovery.html` and `confirmation.html` are regenerated with that host. The design is unchanged (approved layout, palette, typography, Budgee mark and TechCoeur footer).
- Added a plain fallback link under the button ("If the button does not work, copy this link…") and a single-use and expiry note. The unsolicited-request notice is kept.
- The recovery link is the BG-60 token-hash link: `{{ .RedirectTo }}?token_hash={{ .TokenHash }}&type=recovery`.
- Blocked images: each logo has alt text, and "budgee." and "TechCoeur" are live text, so the purpose and button stay readable.

## Install in Supabase (Staging-Budgee)

Only do this after the PWA deploy from `main` serves the logos. Open `https://budgeeapp.techcoeur.com/email/budgee-symbol.png` in a private window to check.

1. Supabase dashboard → project → Authentication → Emails → Templates → **Reset password**.
2. Subject: `Reset your Budgee password`.
3. Body: replace everything with the contents of `emails/supabase/recovery.html`, then save.
4. Optional, same steps for **Confirm signup**: subject `Welcome to Budgee`, body `emails/supabase/confirmation.html`.
5. Check Authentication → URL Configuration: Site URL `https://budgeeapp.techcoeur.com`, Redirect URLs include `https://budgeeapp.techcoeur.com/auth-callback`.

If custom SMTP is not configured, Supabase's built-in mailer may only deliver to project team members and is rate limited. Delivery and inbox placement are tracked in BG-54.

Rollback: Templates → Reset password → paste the previous body (Supabase default: `<h2>Reset Password</h2><p>Follow this link to reset the password for your user:</p><p><a href="{{ .ConfirmationURL }}">Reset Password</a></p>`). The app still accepts the old PKCE link.

## Evidence

Local Chromium renders of the export (light, dark and blocked images, 390 px wide) are in the project files under `budgee-bg58/`. These are previews only. The ticket requires checks on real delivered emails (Gmail on iPhone and desktop, dark mode, images blocked) with a disposable account after installation.
