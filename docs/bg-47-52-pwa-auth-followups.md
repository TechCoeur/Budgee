# BG-47 to BG-52: PWA sign-in and staging follow-ups (4 Dec 2026)

Found during PWA testing on 4 Dec 2026. This page records what the code now does, and the dashboard settings and checks that are outside the repository. Nothing below is marked done until it is checked and its evidence recorded in Jira.

## BG-47: recovery link opened the native-app scheme

**Code state.** On web, `Authentication.callbackUrl` is already the same-origin HTTPS address `<origin>/auth-callback`, and `isAuthCallback` accepts only that address with a single PKCE `code` or a provider error. Native builds keep `com.techcoeur.budgee://auth-callback`.

**Likely cause of the observed link.** Supabase only uses a requested `redirect_to` when it matches an entry in Redirect URLs. Otherwise it falls back to the project's **Site URL**. A reset email carrying `com.techcoeur.budgee://auth-callback` from a PWA request means the PWA origin was not allowed and the Site URL (or fallback) pointed at the native scheme. This is inferred, not yet confirmed from the Staging-Budgee settings.

**Settings to check (Supabase → Authentication → URL Configuration, Staging-Budgee):**

1. Site URL: `https://budgeeapp.techcoeur.com` (the stable PWA). Not the native scheme.
2. Redirect URLs include exactly `https://budgeeapp.techcoeur.com/auth-callback`, plus `com.techcoeur.budgee://auth-callback` for native builds. Avoid broad wildcards. Add a commit preview's exact callback only while testing that preview.

**Acceptance to record:** a fresh reset from the stable PWA on desktop and on a phone browser returns to `https://budgeeapp.techcoeur.com/auth-callback?code=…`, shows *Choose a new password*, and a fresh sign-in works with the new password. Also check that an expired or reused link shows the "request a new link" notice. Do not paste links, codes or tokens into Jira or screenshots.

Native Universal Links and App Links stay deferred with the native builds.

## BG-48 and BG-51: sign-in forms (code)

* `features/authentication/auth_messages.dart` maps stable Supabase error codes (and status codes when no code is present) to fixed messages. Provider text, tokens and emails are never shown or logged.
* Sign-in uses one message for wrong email or wrong password. A reset request still shows the same notice for every provider response; only a request that never reached the provider (offline) says to retry, which reveals nothing about the account.
* The 12-character policy is shown under new-password fields before submit.
* Every password field uses `PasswordField`, which starts hidden and has a labelled show/hide button.
* Covered by `test/auth_forms_test.dart`.

## BG-49: recovery email in Spam

**App change:** the reset notice now says to check Spam or All Mail. It still does not claim delivery.

**Outside the repo**, continuing `docs/bg-10-mail-delivery.md` (which on 14 Nov 2026 found no SPF or DMARC record for the sending domain and an unconfirmed DKIM selector):

1. Confirm in Supabase → Authentication → SMTP Settings which sender address and provider Staging-Budgee uses now.
2. Have the domain administrator publish SPF, enable DKIM and start DMARC at `p=none`, as proposed in the BG-10 page.
3. Check that the recovery template's sender name says Budgee and that the subject and body are recognisable.
4. Send fresh resets to a disposable Gmail account and one other provider. Record per provider whether it reached Inbox or Spam, and the SPF/DKIM/DMARC results from the message headers. Do not keep the link.

## BG-52: staging readiness 503 after PWA sign-in

**Root cause (from Jira comments, 4 Dec 2026).** Staging-Budgee was missing the BG-29 account privacy migration: `privacy_consents` and `account_deletion_jobs` did not exist and EF migration history ended at BG-28. The runtime safety check (`RuntimeSecurityInterceptor.EnsureSafe`) correctly refused the connection, so `/health/ready` returned 503 and `/api/v1/me/deletion` returned 500 while `/health/live` stayed 200.

**Recovery.** The schema owner applied the reviewed BG-29 migration in Staging-Budgee. At about 15:13 Asia/Manila, `/health/ready` returned 200 twice and an unauthenticated `/api/v1/me` returned 401 as expected. No interceptor bypass or RLS change was made.

**Still open before Done:**

1. Sign in on `https://budgeeapp.techcoeur.com` with a disposable account and confirm the account, privacy and wallet screens load.
2. Confirm `__EFMigrationsHistory` lists the BG-29 migration as latest (read-only query).
3. Add a Render health-check alert (or an uptime monitor on `/health/ready`) that notifies on repeated failures.

**Prevention.** Apply release migrations through the reviewed release script and its preflight before deploying a backend that depends on them, and check `/health/ready` after every deploy.
