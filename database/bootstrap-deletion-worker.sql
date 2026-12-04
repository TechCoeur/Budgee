-- Run as a schema owner/admin. Set the password through protected operator tooling.
DO $$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_deletion_worker') THEN
    CREATE ROLE budgee_deletion_worker LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
      NOINHERIT NOREPLICATION NOBYPASSRLS;
  END IF;
  IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'budgee_deletion_worker'
      AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls OR NOT rolcanlogin))
     OR EXISTS (SELECT FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.member WHERE r.rolname = 'budgee_deletion_worker')
     OR EXISTS (SELECT FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE r.rolname = 'budgee_deletion_worker')
     OR EXISTS (SELECT FROM pg_proc p JOIN pg_roles r ON r.oid = p.proowner WHERE r.rolname = 'budgee_deletion_worker') THEN
    RAISE EXCEPTION 'Deletion worker role must be unprivileged and own no objects.';
  END IF;
END $$;
