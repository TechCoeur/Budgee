# BG-10: Google SMTP delivery follow-up

On November 14, 2026, Supabase accepted recovery requests and the Google sender's Sent folder contained the corresponding messages. The operator received recovery mail in Gmail, but the iCloud test inbox did not receive its messages. No sender bounce was found at investigation time. Delivery into iCloud remains unverified.

Read-only public DNS checks found no SPF TXT at the sending domain (`techcoeur.com`) and no DMARC policy. The default Google DKIM selector also returned NXDOMAIN; the actual configured selector and message signature must still be checked. Apple's [postmaster guidance](https://support.apple.com/102322) calls for SPF, DKIM and a published DMARC policy. These gaps may affect delivery; only the Google Workspace delivery logs or recipient-side evidence can establish this message's outcome.

## Proposed domain authentication setup

An authorized domain administrator should inventory all legitimate domain senders before publishing an SPF policy. If Google Workspace is the **only** sender, Google's [SPF instructions](https://knowledge.workspace.google.com/admin/security/set-up-spf) specify this record:

| Type | Host | Value |
|---|---|---|
| TXT | `@` | `v=spf1 include:_spf.google.com ~all` |

If there are other senders, consolidate their authorizations into one SPF record rather than adding multiple SPF records. Existing website and mail-routing records should be retained.

For DKIM, use Google Admin → Apps → Google Workspace → Gmail → Authenticate email. Check the selected sending domain and current status first. If a key is needed, the administrator generates it in Google Admin and publishes the **exact host and public TXT value Google supplies**, then starts authentication after DNS propagation. Do not invent a public key or store any private key/app password in the repository. Follow Google's [DKIM setup](https://knowledge.workspace.google.com/admin/security/set-up-dkim).

After SPF and DKIM are verified, the domain administrator can begin DMARC with a monitoring policy:

| Type | Host | Value |
|---|---|---|
| TXT | `_dmarc` | `v=DMARC1; p=none` |

This initial policy does not request quarantine or rejection. A reporting mailbox and stricter enforcement require a separate domain-wide review; no reporting address is assumed here. Follow Google's [DMARC setup](https://knowledge.workspace.google.com/admin/security/set-up-dmarc).

These are proposals, not applied changes. Public DNS names currently use `registrar-servers.com`; domain-provider access and verification are required before publication.

## Delivery verification

1. In Google Admin's Email Log Search, search the configured sender, affected recipient and observed request times. Inspect the recipient's delivery events, including any temporary or permanent SMTP rejection. Google distinguishes [submission, delivery and rejection states](https://knowledge.workspace.google.com/admin/gmail/advanced/email-log-search-delivery-status-definitions).
2. Ask the recipient to check iCloud webmail Inbox and Junk. Avoid repeated reset requests while diagnosing; only the latest link should be used on the requesting device.
3. After authentication configuration propagates, request a fresh recovery email and inspect the received message's authentication results. Confirm SPF/DKIM/DMARC pass and that the real reset link opens the app on the requesting device.
4. Retain only sanitized outcomes. Keep app passwords, verification codes, recovery URLs, message bodies and session tokens out of Jira, Git and logs.
