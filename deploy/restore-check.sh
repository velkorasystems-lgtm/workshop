#!/bin/sh
# Restore drill. Takes one backup folder made by backup.sh and proves it can be used:
#   1. the checksums in SHA256SUMS still match,
#   2. there is a dump for the control database and for every garage it lists,
#   3. every database restores into a separate copy (restorecheck_<name>), never over the live one,
#   4. the row count of every table in the copy is compared with the live database (when there is one),
#   5. every uploaded file the restored database still points to is in files.tar.gz with the SHA-256 taken at upload.
# The copies are dropped at the end unless KEEP=1. Works on a fresh server too: the live database and the app's login
# need not exist there.
#
#   PGHOST=localhost PGUSER=velkora PGPASSWORD=... sh restore-check.sh /srv/backups/20261217-0200
#
# Row counts can differ a little from the live database when people worked after the backup was made. Run it straight
# after a backup (backup.sh once) for an exact match.
set -eu

dir="${1:?Give the backup folder}"
KEEP="${KEEP:-0}"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
problems=0

restore() { # restore <dump file> <into database>
  psql -d postgres -q -v ON_ERROR_STOP=1 -c "DROP DATABASE IF EXISTS \"$2\"" >/dev/null 2>&1
  psql -d postgres -q -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$2\"" >/dev/null
  # No owners and no rights from the old server: the copy is only read here.
  pg_restore -d "$2" --no-owner --no-privileges --exit-on-error "$1"
}
done_with() { [ "$KEEP" = "1" ] || psql -d postgres -q -c "DROP DATABASE \"$1\"" >/dev/null; }
live_exists() { [ -n "$(psql -d postgres -At -c "SELECT 1 FROM pg_database WHERE datname = '$1'")" ]; }

echo "Checking $dir"
(cd "$dir" && sha256sum -c --quiet SHA256SUMS) || { echo "Checksums do not match. This backup is damaged."; exit 1; }
echo "  checksums match"

# Which garages the backup holds, from its own control database.
[ -f "$dir/velkora_control.dump" ] || { echo "velkora_control.dump is missing from this backup."; exit 1; }
restore "$dir/velkora_control.dump" restorecheck_velkora_control
psql -d restorecheck_velkora_control -At -F ' ' -c "SELECT database_name, slug FROM tenants ORDER BY database_name" > "$work/garages.txt"
echo "  garages in this backup: $(cut -d' ' -f2 "$work/garages.txt" | tr '\n' ' ')"
while read -r db slug; do
  [ -f "$dir/$db.dump" ] || { echo "  MISSING: no dump of $db ($slug)"; problems=$((problems + 1)); }
done < "$work/garages.txt"
done_with restorecheck_velkora_control

if [ -f "$dir/files.tar.gz" ]; then
  mkdir -p "$work/files"
  tar -C "$work/files" -xzf "$dir/files.tar.gz"
fi

for dump in "$dir"/*.dump; do
  db=$(basename "$dump" .dump)
  [ "$db" = "velkora_control" ] && continue
  copy="restorecheck_$db"
  restore "$dump" "$copy"

  tables=$(psql -d "$copy" -At -c "SELECT quote_ident(table_name) FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY 1")
  n=0; diff=0
  if live_exists "$db"; then
    for t in $tables; do
      a=$(psql -d "$copy" -At -c "SELECT count(*) FROM $t")
      b=$(psql -d "$db" -At -c "SELECT count(*) FROM $t" 2>/dev/null || echo "missing")
      n=$((n + 1))
      if [ "$b" = "missing" ]; then problems=$((problems + 1)); echo "  $db.$t: in the backup, missing from the live database"
      elif [ "$a" != "$b" ]; then diff=$((diff + 1)); echo "  $db.$t: backup $a rows, live $b"; fi
    done
    echo "  $db restored: $n tables, $diff with a different row count"
  else
    echo "  $db restored: $(echo "$tables" | wc -w) tables (no live database here to compare with)"
  fi

  slug=$(awk -v d="$db" '$1 == d {print $2}' "$work/garages.txt")
  if [ -n "$slug" ]; then
    psql -d "$copy" -At -F ' ' -c "SELECT sha256, storage_key FROM job_documents WHERE deleted_at IS NULL AND removed_from_server_at IS NULL" > "$work/expect.txt"
    total=0; bad=0
    while read -r sha key; do
      total=$((total + 1))
      f="$work/files/$slug/$key"
      if [ ! -f "$f" ]; then bad=$((bad + 1)); echo "    missing file $key"; continue; fi
      got=$(sha256sum "$f" | cut -d' ' -f1)
      if [ "$got" != "$sha" ]; then bad=$((bad + 1)); echo "    changed file $key"; fi
    done < "$work/expect.txt"
    echo "  $db files: $total expected, $bad missing or changed"
    problems=$((problems + bad))
  fi
  done_with "$copy"
done

if [ "$problems" -gt 0 ]; then echo "RESTORE CHECK FAILED: $problems problems."; exit 1; fi
echo "Restore check passed."
