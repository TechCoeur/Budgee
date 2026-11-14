#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
command -v psql >/dev/null
certificate="$PWD/database/certificates/supabase-prod-ca-2021.crt"
[[ -f "$certificate" ]] || { echo 'Supabase public CA certificate is missing.' >&2; exit 1; }
echo 'This sets the restricted budgee_api password for the Supabase project you specify.'
echo 'Enter the existing postgres owner password, then the new runtime password twice.'
echo 'Keep the runtime password in your approved secret manager, separate from the owner password.'
read -r -p 'Supabase project ref (from https://<project-ref>.supabase.co): ' project_ref
if [[ ! "$project_ref" =~ ^[a-z0-9]{20}$ ]]; then
  echo 'Invalid project ref. Copy the subdomain from your Supabase Project URL.' >&2
  exit 1
fi
read -r -p 'Copy the exact Session pooler host from Supabase Connect: ' pooler_host
if [[ ! "$pooler_host" =~ ^aws-[0-9]+-[a-z0-9-]+\.pooler\.supabase\.com$ ]]; then
  echo 'Invalid Session pooler hostname. Copy the exact host shown by Supabase Connect.' >&2
  exit 1
fi
# psql prompts on the terminal and hashes the new password before sending ALTER ROLE.
# No password appears in argv, shell history, a saved SQL snippet or this script.
connection="host=$pooler_host port=5432 dbname=postgres user=postgres.$project_ref sslmode=verify-full sslrootcert='$certificate' connect_timeout=10"
env -u PGPASSWORD -u PGOPTIONS psql "$connection" --no-psqlrc --password --set=ON_ERROR_STOP=1 --command='\password budgee_api'
