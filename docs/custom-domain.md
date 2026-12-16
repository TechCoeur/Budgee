# Custom domain: budgeeapp.techcoeur.com

On 2026-12-16 the PWA moved from `https://budgee-1be.pages.dev` to the custom domain `https://budgeeapp.techcoeur.com` (same Cloudflare Pages project). The API stays at `https://budgee-des7.onrender.com`.

## Changed in the repository

- API CORS (`backend/Budgee.Api/Program.cs`, policy `BudgeePwa`): allows `https://budgeeapp.techcoeur.com` and, during the move, `https://budgee-1be.pages.dev`. Remove the old origin once nobody uses it.
- Email logo host (`SupabaseEmailTemplates.AssetBaseUrl`, `emails/supabase/*.html`): `https://budgeeapp.techcoeur.com/email/`.
- Install guide QR and copyable link (`install_guide.dart`, `stablePwaUrl`): `https://budgeeapp.techcoeur.com/`.
- Docs that named the old stable address.

Not changed, because they already follow the page's own address: the sign-up and password-recovery callback (`Uri.base` + `/auth-callback`), the PWA manifest (`start_url: "."`), the service worker and the in-app user guide.

## Outside the repository (manual)

1. **Render, service budgee-des7:** after this change merges, run Manual Deploy → Deploy latest commit (auto-deploy is off). Until then the API rejects browser calls from the new domain (CORS). No environment variable changes: `AllowedHosts` is the API's own host and stays `budgee-des7.onrender.com`.
2. **Supabase (Staging-Budgee) → Authentication → URL Configuration:**
   - Site URL: `https://budgeeapp.techcoeur.com`
   - Redirect URLs: add `https://budgeeapp.techcoeur.com/auth-callback`. Keep `https://budgee-1be.pages.dev/auth-callback` until the old address is retired, and keep `com.techcoeur.budgee://auth-callback`.
3. **Supabase → Authentication → Emails:** paste the updated `emails/supabase/recovery.html` (Reset password) and `emails/supabase/confirmation.html` (Confirm sign up) so logos load from the new domain.
4. **Cloudflare:** Pages project → Custom domains shows `budgeeapp.techcoeur.com` as Active with an issued certificate. The DNS record is `CNAME budgeeapp → budgee-1be.pages.dev`. GitHub Actions variables (`BUDGEE_PAGES_PROJECT`, `BUDGEE_API_BASE_URL`, Supabase values) do not change.
5. **Google Cloud (Gmail API sender):** nothing required. The Gmail OAuth client uses a server-side refresh token and has no web origin or redirect tied to the PWA.

## Checks after the steps above

- Open `https://budgeeapp.techcoeur.com/email/budgee-symbol.png` in a private window: the logo loads.
- Sign in on the new domain: the login code arrives and Home loads (no CORS error in the browser console).
- Request a password reset from the new domain: the email link opens `https://budgeeapp.techcoeur.com/auth-callback?...`.

## Users with the old Home Screen app

Browser storage is per address, so the new domain starts signed out with no saved PIN. Installed copies from `budgee-1be.pages.dev` keep working while that origin stays in CORS and the redirect list. Ask users to open the new address, sign in and Add to Home Screen again, then delete the old icon. Only after that, optionally redirect `budgee-1be.pages.dev` to the new domain (Cloudflare Bulk Redirects) and remove the old origin from CORS and Supabase.
