#!/usr/bin/env bash
# Picks the API and Supabase settings for the PWA build (see docs/environments.md).
# main -> production values. Any other branch -> staging values when all three are set,
# otherwise the production values (the behaviour before develop existed).
set -euo pipefail

if [[ "${TARGET_BRANCH:-}" == "main" ]]; then
  label=production
  api="${PROD_API_BASE_URL:-}"; supabase="${PROD_SUPABASE_URL:-}"; key="${PROD_SUPABASE_PUBLISHABLE_KEY:-}"
elif [[ -n "${STAGING_API_BASE_URL:-}" && -n "${STAGING_SUPABASE_URL:-}" && -n "${STAGING_SUPABASE_PUBLISHABLE_KEY:-}" ]]; then
  label=staging
  api="$STAGING_API_BASE_URL"; supabase="$STAGING_SUPABASE_URL"; key="$STAGING_SUPABASE_PUBLISHABLE_KEY"
else
  if [[ -n "${STAGING_API_BASE_URL:-}${STAGING_SUPABASE_URL:-}${STAGING_SUPABASE_PUBLISHABLE_KEY:-}" ]]; then
    echo "::error::Set all three STAGING_BUDGEE_* variables (API base URL, Supabase URL, publishable key), not only some of them."
    exit 1
  fi
  label="staging (using production settings: STAGING_BUDGEE_* variables are not set yet)"
  echo "::warning::STAGING_BUDGEE_* variables are not set, so this build uses the production API and Supabase."
  api="${PROD_API_BASE_URL:-}"; supabase="${PROD_SUPABASE_URL:-}"; key="${PROD_SUPABASE_PUBLISHABLE_KEY:-}"
fi

echo "Budgee PWA build for ${TARGET_BRANCH:-unknown branch}: $label, API $api"
{
  echo "API_BASE_URL=$api"
  echo "SUPABASE_URL=$supabase"
  echo "SUPABASE_PUBLISHABLE_KEY=$key"
} >> "${GITHUB_ENV:?GITHUB_ENV is not set}"
