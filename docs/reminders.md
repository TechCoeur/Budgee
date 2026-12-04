# In-app reminders (BG-34)

Decision (Jeanne, 2026-12-04): while Budgee is web/PWA only, reminders appear **inside the app only**. There is no FCM, web push or lock-screen notification yet. Push delivery comes with the native iOS/Android apps and can reuse these records.

## What users see

- A bell in the app bar shows the number of unread reminders. The Reminders screen lists them, and each can be dismissed.
- Kinds: **Payment due** (an unpaid, uncancelled obligation due within the lead time), **Possible shortage** (the forecast shows a shortage within the lead time), and **Weekly report ready**.
- Wording is generic, for example "Payment due tomorrow" with "Open Budgee to review the payment." No amount, payee, expense or debt name, or balance is stored in a notice or returned in its text. Details are only visible on the authenticated screens.
- Reminder settings: each kind can be turned on or off, and the lead time is 0–7 days (default 2). All kinds are on by default. Quiet hours are not needed because in-app reminders never interrupt; they will matter when push is added.

## How it works

- The BG-33 queue creates a `daily_reminders` job per tenant and local day. `ReminderService.CreateDue` adds at most one `in_app_notices` row per kind, subject and date (`(UserId, DedupKey)` is unique). It runs through the idempotent mutation path, so retries and concurrent runs add nothing.
- The `weekly_report` job adds one "report ready" notice per report (deduplicated by report id).
- **Suppression is rechecked on every read.** `GET /notices` hides a payment notice once the obligation is paid or cancelled or its date has passed. It hides a shortage notice once the forecast no longer shows that shortage. It hides any kind the user turned off, and anything dismissed. So a reminder queued before something was resolved is never shown.
- Deleted accounts: their jobs are discarded (BG-33), and `finish_account_deletion` removes notices and settings.

## API

| Method | Path | |
|---|---|---|
| GET | `/api/v1/notices` | Active reminders, newest first |
| POST | `/api/v1/notices/{id}/read` | Mark as read (idempotent) |
| POST | `/api/v1/notices/{id}/dismiss` | Dismiss (idempotent) |
| GET/PUT | `/api/v1/reminder-settings` | `paymentDueEnabled`, `shortageEnabled`, `weeklyReportEnabled`, `leadDays` (0–7) |

## Later, with native push

Add device-token registration (tenant-owned and consented), quiet hours in the user's timezone, and a sender job. The sender should re-run the same suppression check just before sending, and record one intended delivery per notice. Provider delivery is at-least-once, so the policy should be documented rather than promising exactly-once delivery.
