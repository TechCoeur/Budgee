-- Read-only guard: run as the reviewed owner before applying the generated EF script.
-- Earlier foundation checkouts used public.__EFMigrationsHistory. Never replay those
-- migrations blindly or relocate a history table belonging to another application.
DO $$ BEGIN
  IF to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN
    IF EXISTS (SELECT FROM public."__EFMigrationsHistory"
               WHERE "MigrationId" IN ('20261010131457_InitialBudget', '20261010131532_TenantIsolation')) THEN
      RAISE EXCEPTION 'Legacy Budgee migration history exists in public. Review and relocate only Budgee history before proceeding; no data was changed.';
    END IF;
  END IF;
  IF EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
             WHERE n.nspname = 'budgee' AND c.relkind IN ('r', 'p') AND c.relname <> '__EFMigrationsHistory')
     AND to_regclass('budgee."__EFMigrationsHistory"') IS NULL THEN
    RAISE EXCEPTION 'Budgee tables exist without private migration history. Reconcile the existing schema before applying migrations; no data was changed.';
  END IF;
END $$;
