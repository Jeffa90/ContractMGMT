#!/bin/bash
# Starts the local SQL Server (installed from Microsoft's apt packages, see docs/working-with-claude.md) if it isn't running, and waits
# until a login works. It sometimes stops on its own in a cloud container: just run this again.
source "$(dirname "$0")/env.sh"
if ! pgrep -f /opt/mssql/bin/sqlservr >/dev/null; then
  (cd /tmp && runuser -u mssql -- /opt/mssql/bin/sqlservr > "${DEV_DATA}-sqlservr.log" 2>&1 &)
fi
for i in $(seq 1 60); do sql -Q "SELECT 1" >/dev/null 2>&1 && { echo "SQL Server is up."; exit 0; }; sleep 2; done
echo "SQL Server didn't start; see ${DEV_DATA}-sqlservr.log" >&2; exit 1
