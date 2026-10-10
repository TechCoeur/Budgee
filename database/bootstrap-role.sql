-- Run once with a separate schema-owner/admin account in DEVELOPMENT or reviewed deployment setup.
-- No password is stored in this file. Assign a strong password through your protected admin workflow.
DO $$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN
    CREATE ROLE budgee_api LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
  END IF;
END $$;
-- Run EF migrations AFTER creating this role. TenantIsolation grants only required privileges.
-- Keep schema-owner/migration credentials separate. Do not grant postgres/service_role membership.
