using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Budgee.Infrastructure.Persistence;

// Check the effective server role on every pool checkout, before any tenant data is queried.
// Migration contexts deliberately do not register this runtime-only interceptor.
public sealed class RuntimeSecurityInterceptor : DbConnectionInterceptor
{
    public const string AuditSql = """
        SELECT current_user = 'budgee_api' AND session_user = 'budgee_api'
          AND EXISTS (SELECT FROM pg_roles WHERE rolname = current_user
              AND rolcanlogin AND NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls))
          AND NOT EXISTS (SELECT FROM pg_auth_members WHERE member = (SELECT oid FROM pg_roles WHERE rolname = current_user))
          AND NOT EXISTS (SELECT FROM pg_namespace WHERE nspowner = (SELECT oid FROM pg_roles WHERE rolname = current_user))
          AND NOT EXISTS (SELECT FROM pg_class WHERE relowner = (SELECT oid FROM pg_roles WHERE rolname = current_user))
          AND NOT EXISTS (SELECT FROM pg_proc WHERE proowner = (SELECT oid FROM pg_roles WHERE rolname = current_user))
          AND NOT EXISTS (SELECT FROM pg_database WHERE datdba = (SELECT oid FROM pg_roles WHERE rolname = current_user))
          AND COALESCE(has_schema_privilege(current_user, to_regnamespace('budgee'), 'USAGE'), false)
          AND NOT COALESCE(has_schema_privilege(current_user, to_regnamespace('budgee'), 'CREATE'), true)
          AND (SELECT bool_and(COALESCE(c.relrowsecurity AND c.relforcerowsecurity
              AND has_table_privilege(current_user, c.oid, 'SELECT')
              AND has_table_privilege(current_user, c.oid, 'INSERT')
              AND has_table_privilege(current_user, c.oid, 'UPDATE') = (t.name IN ('wallets','income_events','debts','obligations','savings_goals','privacy_consents','reminder_settings','in_app_notices','milestone_settings','milestones','auth_sessions','mfa_challenges','user_security'))
              AND has_any_column_privilege(current_user, c.oid, 'UPDATE') = (t.name IN ('wallets','income_events','debts','obligations','savings_goals','privacy_consents','reminder_settings','in_app_notices','milestone_settings','milestones','auth_sessions','mfa_challenges','user_security'))
              AND NOT has_any_column_privilege(current_user, c.oid, 'REFERENCES')
              AND NOT has_table_privilege(current_user, c.oid, 'DELETE,TRUNCATE,REFERENCES,TRIGGER')
              AND (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid) = 1
              AND EXISTS (SELECT FROM pg_policy p WHERE p.polrelid = c.oid AND p.polname = 'tenant_isolation'
                  AND p.polcmd = '*' AND p.polpermissive AND p.polroles = ARRAY[0::oid]
                  AND pg_get_expr(p.polqual, p.polrelid) = '(("UserId")::text = current_setting(''budgee.user_id''::text, true))'
                  AND pg_get_expr(p.polwithcheck, p.polrelid) = '(("UserId")::text = current_setting(''budgee.user_id''::text, true))'), false))
            FROM unnest(ARRAY['wallets','income_events','debts','obligations','payments','payment_corrections','debt_balance_corrections','audit_events','mutation_receipts','savings_goals','savings_contributions','privacy_consents','weekly_reports','reminder_settings','in_app_notices','milestone_settings','milestones','auth_sessions','mfa_challenges','user_security','account_environments']) t(name)
            LEFT JOIN pg_class c ON c.oid = to_regclass('budgee.' || t.name))
          AND to_regclass('budgee.account_deletion_jobs') IS NOT NULL
          AND NOT COALESCE(has_table_privilege(current_user, to_regclass('budgee.account_deletion_jobs'), 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE'), true)
          AND NOT has_function_privilege(current_user, 'budgee.claim_account_deletion()', 'EXECUTE')
          AND NOT has_function_privilege(current_user, 'budgee.mark_provider_deleted(uuid)', 'EXECUTE')
          AND NOT has_function_privilege(current_user, 'budgee.finish_account_deletion(uuid)', 'EXECUTE')
          AND NOT COALESCE(has_table_privilege(current_user, to_regclass('budgee.scheduled_jobs'), 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE'), false)
          AND NOT COALESCE(has_table_privilege(current_user, to_regclass('budgee.job_schedules'), 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE'), false)
          AND (to_regprocedure('budgee.claim_scheduled_job(integer)') IS NULL
              OR NOT has_function_privilege(current_user, 'budgee.claim_scheduled_job(integer)', 'EXECUTE'))
          AND to_regclass('budgee."__EFMigrationsHistory"') IS NOT NULL
          AND NOT COALESCE(has_table_privilege(current_user, to_regclass('budgee."__EFMigrationsHistory"'), 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE'), true)
        """;

    /// <summary>
    /// The audit as a statement that raises an error when the audit fails, so later statements sent
    /// in the same batch (tenant setting, request gates) never run on an unsafe connection.
    /// </summary>
    public const string AbortingAuditSql =
        "SELECT CASE WHEN (" + AuditSql + ") THEN true ELSE current_setting('budgee.runtime_audit_failed')::boolean END";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = connection.CreateCommand();
        command.CommandText = AuditSql;
        EnsureSafe(command.ExecuteScalar());
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = AuditSql;
        EnsureSafe(await command.ExecuteScalarAsync(ct));
    }

    public static void EnsureSafe(object? result)
    {
        if (result is not true) throw new InvalidOperationException("Runtime database security checks failed. Review role, grants, migrations and tenant policies with the schema owner.");
    }
}
