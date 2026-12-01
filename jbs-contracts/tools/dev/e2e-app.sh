#!/bin/bash
# A fresh copy of the app for the browser tests, on http://localhost:5091 (database E2E, emptied each start).
# Then, in another shell: cd web && E2E_BASE_URL=http://localhost:5091 npx playwright test --trace off
source "$(dirname "$0")/env.sh"
sql -Q "IF DB_ID('E2E') IS NOT NULL BEGIN ALTER DATABASE E2E SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE E2E; END; CREATE DATABASE E2E;" >/dev/null
rm -rf "$DEV_DATA/E2E"
app_env E2E
export ASPNETCORE_ENVIRONMENT=Testing ASPNETCORE_URLS=http://localhost:5091
cd "$REPO/api" && exec dotnet run -c Release --no-launch-profile
