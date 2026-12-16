-- Reviewed owner operation, including when the runtime role was created after migrations.
-- Reapply safely; never grant ownership, CREATE, DELETE, TRUNCATE or role membership.
GRANT USAGE ON SCHEMA budgee TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.wallets, budgee.income_events, budgee.debts, budgee.obligations TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.savings_goals TO budgee_api;
GRANT SELECT, INSERT ON budgee.savings_contributions TO budgee_api;
GRANT SELECT, INSERT ON budgee.payments, budgee.payment_corrections, budgee.debt_balance_corrections, budgee.audit_events, budgee.mutation_receipts TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.privacy_consents TO budgee_api;
GRANT EXECUTE ON FUNCTION budgee.deletion_phase(), budgee.request_account_deletion() TO budgee_api;
GRANT SELECT, INSERT ON budgee.weekly_reports TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.reminder_settings, budgee.in_app_notices TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.milestone_settings, budgee.milestones TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.auth_sessions, budgee.mfa_challenges, budgee.user_security TO budgee_api;
GRANT SELECT, INSERT ON budgee.payment_receipts TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.planned_payments TO budgee_api;
GRANT SELECT, INSERT, UPDATE ON budgee.ai_consents TO budgee_api;
GRANT SELECT, INSERT ON budgee.account_environments TO budgee_api;
