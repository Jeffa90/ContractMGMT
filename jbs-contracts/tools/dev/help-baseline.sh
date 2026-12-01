#!/bin/bash
# Makes the help videos' starting point once: a fresh HelpVideos database with the fictional demo data loaded, saved as
# /var/opt/mssql/data/HelpVideos.bak, and its documents folder kept beside it.
source "$(dirname "$0")/env.sh"
sql -Q "IF DB_ID('HelpVideos') IS NOT NULL BEGIN ALTER DATABASE HelpVideos SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE HelpVideos; END; CREATE DATABASE HelpVideos;" >/dev/null
rm -rf "$DEV_DATA/HelpVideos" "$DEV_DATA/HelpVideos.files"
app_env HelpVideos
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5090
(cd "$REPO/api" && dotnet run -c Release --no-launch-profile > "$DEV_DATA/help-baseline.log" 2>&1) &
app=$!
for i in $(seq 1 90); do curl -s http://localhost:5090/health/live | grep -q Healthy && break; sleep 2; done
curl -sf -X POST -H 'X-Signed-In-As: DEMO\amorgan' -H 'X-JBS-Contracts: 1' http://localhost:5090/api/admin/demo-data >/dev/null
kill "$app"; sleep 3; pkill -f "JbsContracts.Api" || true
sql -Q "BACKUP DATABASE HelpVideos TO DISK='/var/opt/mssql/data/HelpVideos.bak' WITH INIT" >/dev/null
cp -r "$DEV_DATA/HelpVideos" "$DEV_DATA/HelpVideos.files"
echo "Baseline saved."
