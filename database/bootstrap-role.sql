-- Run once with a separate schema-owner/admin account in DEVELOPMENT or reviewed deployment setup.
-- No password is stored in this file. Assign a strong password through your protected admin workflow.
DO $$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api') THEN
    CREATE ROLE budgee_api LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
  END IF;
  IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_api'
      AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls OR NOT rolcanlogin))
     OR EXISTS (SELECT FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.member WHERE r.rolname = 'budgee_api')
     OR EXISTS (SELECT FROM pg_namespace n JOIN pg_roles r ON r.oid = n.nspowner WHERE r.rolname = 'budgee_api')
     OR EXISTS (SELECT FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE r.rolname = 'budgee_api')
     OR EXISTS (SELECT FROM pg_proc p JOIN pg_roles r ON r.oid = p.proowner WHERE r.rolname = 'budgee_api')
     OR EXISTS (SELECT FROM pg_database d JOIN pg_roles r ON r.oid = d.datdba WHERE r.rolname = 'budgee_api') THEN
    RAISE EXCEPTION 'Existing budgee_api role is unsafe. Review its privileges/ownership separately; bootstrap did not change them.';
  END IF;
END $$;
-- Run EF migrations AFTER creating this role. TenantIsolation grants only required privileges.
-- Keep schema-owner/migration credentials separate. Do not grant postgres/service_role membership.
