#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

scope="${1:-all}"
case "$scope" in
  all|backend|mobile) ;;
  *) echo "Usage: $0 [all|backend|mobile]" >&2; exit 2 ;;
esac

if [[ "$scope" != mobile ]]; then
  command -v dotnet >/dev/null || { echo 'Install the SDK in global.json and add dotnet to PATH.' >&2; exit 1; }
  docker info >/dev/null
  dotnet restore Budgee.slnx --locked-mode
  dotnet build Budgee.slnx --no-restore --configuration Release
  dotnet test Budgee.slnx --no-build --configuration Release --logger 'trx;LogFileName=foundation.trx' --results-directory artifacts/test-results
  dotnet tool restore
  dotnet ef migrations has-pending-model-changes --project backend/Budgee.Infrastructure --configuration Release --no-build
  mkdir -p artifacts
  dotnet ef migrations script --idempotent --project backend/Budgee.Infrastructure --configuration Release --no-build --output artifacts/migration-review.sql
fi

if [[ "$scope" != backend ]]; then
  command -v flutter >/dev/null || { echo 'Install Flutter 3.47.7 and add its bin directory to PATH.' >&2; exit 1; }
  cd mobile/budgee_app
  flutter pub get --enforce-lockfile
  dart format --output=none --set-exit-if-changed lib test integration_test
  flutter analyze --no-pub
  flutter test --no-pub --reporter expanded
fi
