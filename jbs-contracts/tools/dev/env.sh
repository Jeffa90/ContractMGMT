#!/bin/bash
# Shared settings for the local developer scripts (sourced, not run). Nothing secret is stored here:
# JBS_SA_PASSWORD is the local SQL Server's sa password, set in your shell (or ~/.jbs-sa) on your own machine.
set -euo pipefail
: "${JBS_SA_PASSWORD:=$(cat ~/.jbs-sa 2>/dev/null || true)}"
if [ -z "$JBS_SA_PASSWORD" ]; then echo "Set JBS_SA_PASSWORD (the local SQL Server's sa password), or put it in ~/.jbs-sa." >&2; exit 1; fi
export JBS_SA_PASSWORD
REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"   # the jbs-contracts folder
DEV_DATA="${JBS_DEV_DATA:-/tmp/jbs-dev}"                       # files the local apps write (documents, logs)
SQLCMD=/opt/mssql-tools18/bin/sqlcmd
sql() { "$SQLCMD" -C -S localhost -U sa -P "$JBS_SA_PASSWORD" -b "$@"; }
conn() { echo "Server=localhost;Database=$1;User Id=sa;Password=$JBS_SA_PASSWORD;TrustServerCertificate=True"; }
# The test copies of the app: header sign-in (tests only), database scripts applied at start, a fictional first admin.
app_env() {
  export Database__ConnectionString="$(conn "$1")"
  export Contracts__AuthMode=Header Contracts__ApplyDatabaseScripts=true Contracts__DataDirectory="$DEV_DATA/$1"
  export Contracts__FirstAdmins__0__Account='DEMO\amorgan' Contracts__FirstAdmins__0__DisplayName='Alex Morgan (demo)' Contracts__FirstAdmins__0__Email='alex.morgan@example.com'
  mkdir -p "$DEV_DATA/$1"
}
