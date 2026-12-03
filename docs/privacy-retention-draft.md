# Budgee privacy and retention proposal (BG-29)

Status: **draft for product/legal/operator review before beta**. Do not present this as a published privacy notice or a completed deletion guarantee.

## Collection and consent

Budgee uses an email/password identity and user-entered wallet settings, income, obligations, debts, payments, corrections, savings goals and accepted plans to calculate an online-first budget. PHP and Asia/Manila are the release-one defaults. No bank account connection or automatic transfer is implemented. The mobile app should ask the user to acknowledge the privacy notice before entering financial data and record notice version, action and UTC instant; this consent control has not yet been implemented.

The API keeps mutation receipts and audit events to explain financial changes and retry outcomes. Operational logs should contain request IDs, operation names, status, duration and safe error codes, never JWTs, passwords, financial values, debt names or raw bodies. Avoid collecting device analytics until a separate consented, content-free metric plan is approved.

## Export

An authenticated export should contain the tenant's wallet preferences, income events, debts, obligations, payments, corrections, savings goals and contributions, and audit/accepted-plan snapshots in versioned JSON. The draft endpoint is `GET /api/v1/me/export` with `schemaVersion: 1` and a consistent database snapshot. The response must use `Cache-Control: no-store`; the client should save it only through a deliberate user action, never copy it to the clipboard automatically. Internal mutation receipt fingerprints and provider tokens are excluded. Cross-tenant completeness remains to be tested.

## Deletion and retention decision needed

The intended flow requires recent reauthentication, explicit final confirmation, a durable pending job, immediate rejection of new financial mutations, Supabase Auth session/user removal, associated token/subscription cleanup, active financial-data deletion, and retry-safe completion states. A failed provider or database step must remain visible as pending/failed for operator recovery. Opening the information screen or cancelling must not mutate anything. **This flow is not implemented; no deletion promise should be shown to users yet.**

Set an explicit maximum for active deletion completion and backup expiry after examining the actual Supabase/Render backup configuration. Restored backups must replay pending/completed deletion tombstones before serving traffic to avoid resurrecting deleted data. Audit and support retention, legal requests and the contact channel need a separate review. Do not claim immediate removal from backups or a statutory deadline without verified policy and provider evidence.
