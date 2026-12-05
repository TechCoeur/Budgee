#!/usr/bin/env bash
# Generates only local, synthetic email previews; never invokes a mail sender.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet restore Budgee.slnx --locked-mode
BUDGEE_EMAIL_PREVIEW_DIR="$PWD/artifacts/email-preview" \
  dotnet test backend/Budgee.Tests --no-restore -c Release \
  --filter 'FullyQualifiedName~EmailTemplateTests.AllVariantsRenderWithoutSendingAndCanBePreviewedOffline'
printf '\nPreviews: %s/artifacts/email-preview\n' "$PWD"
