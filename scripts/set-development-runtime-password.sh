#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
command -v psql >/dev/null
certificate="$PWD/database/certificates/supabase-prod-ca-2021.crt"
[[ -f "$certificate" ]] || { echo 'Supabase public CA certificate is missing.' >&2; exit 1; }
echo 'Target: Staging-Budgee (fnnuwjviishndhkpuhyq), restricted role budgee_api.'
echo 'Enter the existing postgres owner password, then the new runtime password twice.'
echo 'Keep the runtime password in your approved secret manager, separate from the owner password.'
read -r -p 'Copy the Session pooler host from Supabase Connect (aws-<number>-ap-southeast-2.pooler.supabase.com): ' pooler_host
if [[ ! "$pooler_host" =~ ^aws-[0-9]+-ap-southeast-2\.pooler\.supabase\.com$ ]]; then
  echo 'Invalid Sydney Session pooler host. Copy the exact host shown by Supabase Connect.' >&2
  exit 1
fi
# psql prompts on the terminal and hashes the new password before sending ALTER ROLE.
# No password appears in argv, shell history, a saved SQL snippet or this script.
connection="host=$pooler_host port=5432 dbname=postgres user=postgres.fnnuwjviishndhkpuhyq sslmode=verify-full sslrootcert='$certificate' connect_timeout=10"
env -u PGPASSWORD -u PGOPTIONS psql "$connection" --no-psqlrc --password --set=ON_ERROR_STOP=1 --command='\password budgee_api'
