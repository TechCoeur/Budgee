#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
for dependency in dotnet python3; do command -v "$dependency" >/dev/null; done

# Offline preparation only. No supplied owner/runtime credentials are read or used.
export BUDGEE_MIGRATION_CONNECTION='Host=localhost;Database=budgee;Username=budgee_migrator'
mkdir -p artifacts
dotnet restore Budgee.slnx --locked-mode
dotnet build backend/Budgee.Infrastructure --no-restore --configuration Release
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project backend/Budgee.Infrastructure --configuration Release --no-build
dotnet ef migrations script --idempotent --no-transactions --project backend/Budgee.Infrastructure --configuration Release --no-build --output artifacts/ef-development-migrations.sql

python3 - <<'PY'
from pathlib import Path
import hashlib
parts = [
    '-- BG-9: review before applying as owner to the named development database.\n'
    '-- No passwords, public/auth schema changes, test users or financial seed data.\n'
    'BEGIN;\nSET LOCAL lock_timeout = \'5s\';\nSET LOCAL statement_timeout = \'60s\';\n'
    "SELECT pg_advisory_xact_lock(hashtextextended('budgee:deployment', 0));\n",
    Path('database/migration-preflight.sql').read_text(),
    Path('database/bootstrap-role.sql').read_text(),
    Path('artifacts/ef-development-migrations.sql').read_text(encoding='utf-8-sig'),
    Path('database/grant-runtime.sql').read_text(),
    Path('database/verify-runtime.sql').read_text(),
    'COMMIT;\n',
]
output = Path('artifacts/development-migration-review.sql')
output.write_text('\n'.join(parts))
digest = hashlib.sha256(output.read_bytes()).hexdigest()
Path('artifacts/development-migration-review.sha256').write_text(f'{digest}  {output.name}\n')
print(f'Prepared {output}; SHA-256 {digest}. No database was contacted.')
PY
