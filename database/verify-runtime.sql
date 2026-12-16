-- Read-only owner audit. Raises an error rather than reporting a misleading pass.
DO $$
DECLARE
  runtime_oid oid;
  table_name text;
  mutable boolean;
BEGIN
  SELECT oid INTO runtime_oid FROM pg_roles WHERE rolname = 'budgee_api';
  IF runtime_oid IS NULL OR EXISTS (SELECT FROM pg_roles WHERE oid = runtime_oid
      AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls OR NOT rolcanlogin))
     OR EXISTS (SELECT FROM pg_auth_members WHERE member = runtime_oid)
     OR EXISTS (SELECT FROM pg_namespace WHERE nspowner = runtime_oid)
     OR EXISTS (SELECT FROM pg_class WHERE relowner = runtime_oid)
     OR EXISTS (SELECT FROM pg_proc WHERE proowner = runtime_oid)
     OR EXISTS (SELECT FROM pg_database WHERE datdba = runtime_oid) THEN
    RAISE EXCEPTION 'Runtime role has unsafe attributes, membership or ownership.';
  END IF;
  IF NOT has_schema_privilege('budgee_api', 'budgee', 'USAGE')
     OR has_schema_privilege('budgee_api', 'budgee', 'CREATE') THEN
    RAISE EXCEPTION 'Runtime schema privileges are incorrect.';
  END IF;
  FOREACH table_name IN ARRAY ARRAY['wallets', 'income_events', 'debts', 'obligations', 'payments', 'payment_corrections', 'debt_balance_corrections', 'audit_events', 'mutation_receipts', 'savings_goals', 'savings_contributions', 'privacy_consents', 'weekly_reports', 'reminder_settings', 'in_app_notices', 'milestone_settings', 'milestones', 'payment_receipts', 'auth_sessions', 'mfa_challenges', 'user_security', 'planned_payments', 'ai_consents', 'account_environments'] LOOP
    mutable := table_name IN ('wallets', 'income_events', 'debts', 'obligations', 'savings_goals', 'privacy_consents', 'reminder_settings', 'in_app_notices', 'milestone_settings', 'milestones', 'auth_sessions', 'mfa_challenges', 'user_security', 'planned_payments', 'ai_consents');
    IF NOT EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                   WHERE n.nspname = 'budgee' AND c.relname = table_name AND c.relrowsecurity AND c.relforcerowsecurity)
       OR NOT EXISTS (SELECT FROM pg_policies WHERE schemaname = 'budgee' AND tablename = table_name AND policyname = 'tenant_isolation')
       OR (SELECT count(*) FROM pg_policies WHERE schemaname = 'budgee' AND tablename = table_name) <> 1
       OR NOT EXISTS (SELECT FROM pg_policy p WHERE p.polrelid = to_regclass('budgee.' || table_name)
                      AND p.polname = 'tenant_isolation' AND p.polcmd = '*' AND p.polpermissive AND p.polroles = ARRAY[0::oid]
                      AND pg_get_expr(p.polqual, p.polrelid) = '(("UserId")::text = current_setting(''budgee.user_id''::text, true))'
                      AND pg_get_expr(p.polwithcheck, p.polrelid) = '(("UserId")::text = current_setting(''budgee.user_id''::text, true))')
       OR NOT has_table_privilege('budgee_api', 'budgee.' || table_name, 'SELECT')
       OR NOT has_table_privilege('budgee_api', 'budgee.' || table_name, 'INSERT')
       OR has_table_privilege('budgee_api', 'budgee.' || table_name, 'UPDATE') <> mutable
       OR has_any_column_privilege('budgee_api', 'budgee.' || table_name, 'UPDATE') <> mutable
       OR has_any_column_privilege('budgee_api', 'budgee.' || table_name, 'REFERENCES')
       OR has_table_privilege('budgee_api', 'budgee.' || table_name, 'DELETE,TRUNCATE,REFERENCES,TRIGGER') THEN
      RAISE EXCEPTION 'Runtime grants or FORCE RLS are incorrect for %.', table_name;
    END IF;
  END LOOP;
  IF to_regclass('budgee.account_deletion_jobs') IS NULL
     OR has_table_privilege('budgee_api', 'budgee.account_deletion_jobs', 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE')
     OR has_function_privilege('budgee_api', 'budgee.claim_account_deletion()', 'EXECUTE')
     OR has_function_privilege('budgee_api', 'budgee.mark_provider_deleted(uuid)', 'EXECUTE')
     OR has_function_privilege('budgee_api', 'budgee.finish_account_deletion(uuid)', 'EXECUTE') THEN
    RAISE EXCEPTION 'Deletion tombstones are missing or directly accessible.';
  END IF;
  IF to_regclass('budgee.scheduled_jobs') IS NULL OR to_regclass('budgee.job_schedules') IS NULL
     OR has_table_privilege('budgee_api', 'budgee.scheduled_jobs', 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE')
     OR has_table_privilege('budgee_api', 'budgee.job_schedules', 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE')
     OR has_function_privilege('budgee_api', 'budgee.claim_scheduled_job(integer)', 'EXECUTE')
     OR has_function_privilege('budgee_api', 'budgee.enqueue_due_jobs()', 'EXECUTE') THEN
    RAISE EXCEPTION 'Scheduled job queue is missing or directly accessible.';
  END IF;
  IF to_regclass('budgee."__EFMigrationsHistory"') IS NULL
     OR has_table_privilege('budgee_api', 'budgee."__EFMigrationsHistory"', 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE') THEN
    RAISE EXCEPTION 'Private owner-only migration history is missing or exposed.';
  END IF;
END $$;
