#!/bin/sh
# Runs once, when the Postgres volume is first created: makes the limited login the app uses every day.
# It can read and write rows (the app grants that per database after each upgrade) but owns nothing, so it can't
# change or drop tables or switch off the guards on the history tables. An existing volume: see docs/DEPLOYMENT.md.
set -eu
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres --set=pw="$APP_DB_PASSWORD" <<'SQL'
CREATE ROLE velkora_app LOGIN PASSWORD :'pw' NOSUPERUSER NOCREATEDB NOCREATEROLE;
SQL
