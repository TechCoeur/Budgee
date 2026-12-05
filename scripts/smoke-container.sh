#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

# This check only creates and removes its own disposable containers/network.
# It never accepts a live database connection or migration credential.
image="${1:-budgee-api:foundation-validation}"
for dependency in docker dotnet curl python3; do command -v "$dependency" >/dev/null; done
docker info >/dev/null
docker image inspect "$image" >/dev/null
mkdir -p artifacts
bash scripts/prepare-development-migrations.sh

network="budgee-validation-$$"
database="$network-db"
api="$network-api"
network_created=false
database_created=false
api_created=false
cleanup() {
  if $api_created; then docker rm -f "$api" >/dev/null 2>&1 || true; fi
  if $database_created; then docker rm -f "$database" >/dev/null 2>&1 || true; fi
  if $network_created; then docker network rm "$network" >/dev/null 2>&1 || true; fi
}
trap cleanup EXIT
docker network create "$network" >/dev/null
network_created=true
docker run -d --name "$database" --network "$network" -e POSTGRES_PASSWORD=foundation-test-only postgres:17-alpine >/dev/null
database_created=true
# The image starts a temporary socket-only server during initialization.
# Wait for TCP so bootstrap cannot race its shutdown and final startup.
ready=false
for ((attempt=0; attempt<60; attempt++)); do
  if docker exec "$database" pg_isready -h 127.0.0.1 -U postgres >/dev/null 2>&1; then ready=true; break; fi
  sleep 1
done
$ready || { echo 'Disposable PostgreSQL did not become ready.' >&2; exit 1; }
docker exec -i "$database" psql -h 127.0.0.1 -U postgres -v ON_ERROR_STOP=1 < database/bootstrap-role.sql
docker exec "$database" psql -h 127.0.0.1 -U postgres -v ON_ERROR_STOP=1 -c "ALTER ROLE budgee_api PASSWORD 'foundation-test-only';" >/dev/null
# Login MFA stays on: the API refuses to start without SMTP settings. The smoke test never sends mail,
# so these are placeholders.
docker run -d --name "$api" --network "$network" -p 127.0.0.1::8080 \
  -e Supabase__Url=https://foundation-test.supabase.co \
  -e ASPNETCORE_ENVIRONMENT=Testing \
  -e PGPASSWORD=foundation-test-only \
  -e "ConnectionStrings__Budgee=Host=$database;Database=postgres;Username=budgee_api" \
  -e Smtp__Host=smtp.invalid -e Smtp__Username=smoke -e Smtp__Password=smoke-test-only -e Smtp__From=codes@example.invalid \
  -e AllowedHosts=127.0.0.1 "$image" >/dev/null
api_created=true
port="$(docker inspect --format '{{(index (index .NetworkSettings.Ports "8080/tcp") 0).HostPort}}' "$api")"
origin="http://127.0.0.1:$port"
expect_status() {
  local path="$1" expected="$2" status
  for ((attempt=0; attempt<60; attempt++)); do
    status="$(curl --silent --output /dev/null --write-out '%{http_code}' --max-time 2 "$origin$path" || true)"
    if [[ "$status" == "$expected" ]]; then echo "$path -> $status"; return; fi
    sleep 1
  done
  echo "$path expected $expected, got $status" >&2
  return 1
}
expect_status /health/live 200
expect_status /health/ready 503
expect_status /api/v1/me 401
uid="$(docker exec "$api" id -u)"
[[ "$uid" != 0 ]] || { echo 'Runtime must use a non-root user.' >&2; exit 1; }
echo "Runtime UID: $uid"
docker exec -i "$database" psql -h 127.0.0.1 -U postgres -v ON_ERROR_STOP=1 < artifacts/development-migration-review.sql > artifacts/migration-first-apply.log
expect_status /health/ready 200
docker exec -i "$database" psql -h 127.0.0.1 -U postgres -v ON_ERROR_STOP=1 < artifacts/development-migration-review.sql > artifacts/migration-repeat-apply.log
expect_status /health/ready 200
echo 'Container and repeatable migration smoke checks passed.'
