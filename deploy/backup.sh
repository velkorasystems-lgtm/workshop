#!/bin/sh
# Nightly backup of every garage: each database as a pg_dump file, the uploaded files as one archive, and a list of
# SHA-256 checksums so a copy can be checked before it is trusted. Old backups are removed after KEEP_DAYS.
#
# Runs in the "backup" service of docker-compose.yml (a postgres:16 container), or by hand:
#   PGHOST=localhost PGUSER=velkora PGPASSWORD=... FILES_DIR=/srv/files BACKUP_DIR=/srv/backups sh backup.sh once
#
# Needs: PGHOST, PGUSER, PGPASSWORD. Optional: FILES_DIR (default /files), BACKUP_DIR (default /backups),
# KEEP_DAYS (default 14), BACKUP_AT (hour of the day in UTC, 0 to 23, default 2).
set -eu

FILES_DIR="${FILES_DIR:-/files}"
BACKUP_DIR="${BACKUP_DIR:-/backups}"
KEEP_DAYS="${KEEP_DAYS:-14}"
# "08" would be read as a bad octal number, so leading zeros are taken off.
BACKUP_AT=$(echo "${BACKUP_AT:-2}" | sed 's/^0*//'); BACKUP_AT="${BACKUP_AT:-0}"

# One night's backup. Runs in its own process (see the end of the file), so any failed step stops it with set -e and a
# half made backup is never given its final name.
run_backup() {
  stamp=$(date -u +%Y%m%d-%H%M)
  dir="$BACKUP_DIR/$stamp"
  tmp="$dir.partial"
  rm -rf "$tmp"
  mkdir -p "$tmp"

  # The control database (which garage is which) and the database of every garage it lists.
  garages=$(psql -d velkora_control -At -v ON_ERROR_STOP=1 -c "SELECT database_name FROM tenants ORDER BY database_name")
  for db in velkora_control $garages; do
    pg_dump -d "$db" -Fc -Z 6 -f "$tmp/$db.dump"
    [ -s "$tmp/$db.dump" ] || { echo "The dump of $db is empty." >&2; exit 1; }
  done

  if [ -d "$FILES_DIR" ]; then
    # Exit code 1 only means a file changed while it was read (an upload at that moment); that file is caught tomorrow.
    rc=0; tar -C "$FILES_DIR" -czf "$tmp/files.tar.gz" . || rc=$?
    if [ "$rc" -gt 1 ]; then echo "Archiving the files failed (tar exit $rc)." >&2; exit 1; fi
  fi

  (cd "$tmp" && sha256sum ./* > SHA256SUMS)
  echo "Made $(date -u +%Y-%m-%dT%H:%MZ) from $(hostname). Databases: velkora_control $(echo "$garages" | tr '\n' ' ')" > "$tmp/README.txt"

  mv "$tmp" "$dir"
  echo "Backup written to $dir"

  # Only after a good backup, and only folders this script made (yyyymmdd-hhmm), are old ones removed.
  find "$BACKUP_DIR" -mindepth 1 -maxdepth 1 -type d -name '[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]-[0-9][0-9][0-9][0-9]' \
    -mtime "+$KEEP_DAYS" -exec rm -rf {} +
  find "$BACKUP_DIR" -mindepth 1 -maxdepth 1 -type d -name '*.partial' -mmin +720 -exec rm -rf {} +
}

if [ "${1:-}" = "once" ]; then
  run_backup
  exit 0
fi

# Service mode: wait for the hour, back up in a separate process, repeat. A failed night is logged and tried again the
# next night; the backups already made are left as they are.
while true; do
  now_h=$(date -u +%H | sed 's/^0//')
  now_m=$(date -u +%M | sed 's/^0//')
  wait_h=$(( (BACKUP_AT - now_h + 24) % 24 ))
  wait_s=$(( wait_h * 3600 - now_m * 60 ))
  [ "$wait_s" -le 0 ] && wait_s=$(( wait_s + 86400 ))
  echo "Next backup in $(( wait_s / 3600 )) h $(( (wait_s % 3600) / 60 )) min (at ${BACKUP_AT}:00 UTC)."
  sleep "$wait_s"
  sh "$0" once || echo "Backup FAILED at $(date -u +%Y-%m-%dT%H:%MZ). Yesterday's backups are kept." >&2
done
