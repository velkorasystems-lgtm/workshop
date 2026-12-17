#!/bin/sh
# Starts Workshop Desk. When the container starts as root, it first makes the files folder (a mounted disk or
# volume, often owned by root) writable for the app user, then runs the app as that user, not as root.
set -e
cd "$(dirname "$0")"
FILES="${Files__Root:-/app/data/files}"
APP_USER="${APP_UID:-1654}"
mkdir -p "$FILES"
if [ "$(id -u)" = "0" ]; then
  chown -R "$APP_USER:$APP_USER" "$FILES"
  if command -v setpriv >/dev/null 2>&1; then
    exec setpriv --reuid="$APP_USER" --regid="$APP_USER" --clear-groups dotnet Velkora.Workshop.Api.dll "$@"
  fi
  echo "setpriv is not in this image, so the app runs as root." >&2
fi
exec dotnet Velkora.Workshop.Api.dll "$@"
