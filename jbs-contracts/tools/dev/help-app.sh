#!/bin/bash
# The app for recording help videos, on http://localhost:5090, from a known starting point: database HelpVideos restored from the
# baseline (fictional demo data only) before each run, because the videos change things. Make the baseline once with
# help-baseline.sh. Restore BEFORE starting the app (restoring under a running app loses the new database scripts).
# Then, in another shell: cd web && BASE=http://localhost:5090 node help-videos/record.cjs <guide id>
source "$(dirname "$0")/env.sh"
sql -Q "IF DB_ID('HelpVideos') IS NOT NULL ALTER DATABASE HelpVideos SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE HelpVideos FROM DISK='/var/opt/mssql/data/HelpVideos.bak' WITH REPLACE; ALTER DATABASE HelpVideos SET MULTI_USER;" >/dev/null
rm -rf "$DEV_DATA/HelpVideos" && mkdir -p "$DEV_DATA" && { [ -d "$DEV_DATA/HelpVideos.files" ] && cp -r "$DEV_DATA/HelpVideos.files" "$DEV_DATA/HelpVideos" || true; }
app_env HelpVideos
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5090
cd "$REPO/api" && exec dotnet run -c Release --no-launch-profile
