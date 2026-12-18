# Backup and recovery

## What is backed up

| What | How | Where | Kept |
|---|---|---|---|
| Every garage database and `velkora_control` | `pg_dump` custom format, one file each | `backups` volume on the server, one folder per night | 14 days (`BACKUP_KEEP_DAYS`) |
| Uploaded files (estimates, sheets, photos) | one `files.tar.gz` | same folder | 14 days |
| Checksums of the above | `SHA256SUMS` | same folder | 14 days |
| Uploaded files, second copy | the office PC copier (Backup agent) | the garage's own PC | kept by the garage |

The `backup` service in `deploy/docker-compose.yml` runs `deploy/backup.sh` every night at `BACKUP_AT_UTC_HOUR`
(20 UTC, 1:30 in the morning in Sri Lanka). A backup is written to a folder ending in `.partial` and only renamed when
it is complete, so a half written backup is never mistaken for a good one. A failed night is logged by the service
and tried again the next night: check `docker compose logs backup` once a week.

Each office PC keeps its own list of copied files. A new or replacement PC therefore copies every file still on the
server. Switch the old PC off in Settings when it is replaced; its key then stops working at once.

Not covered yet: an off-site copy. The backups volume is on the same disk as the database, so it protects against
mistakes and a damaged database, not against losing the server. Until off-site storage is chosen, copy the newest
backup folder off the server every week (for example with `scp` to the office PC).

On the Render trial there is no `backup` service. Render keeps its own backups of the paid database (see the
database's Recovery page in the Render dashboard), and the office PC copier keeps the files. Take a manual backup
before every deploy: in the database's Shell or from a PC allowed on its Networking page,
`pg_dump -Fc -d <url> -f greenauto-$(date +%Y%m%d).dump`.

## Recovery point and recovery time

Agree these with each garage before go-live. With nightly backups the most that can be lost is one day of work
(recovery point 24 hours), less whatever the office PC has copied. A restore onto a ready server takes under an hour
for databases of today's size (recovery time); a new server adds the time to set it up.

## Checking a backup (restore drill)

Run once a month and after every upgrade, on the server:
```bash
docker compose exec backup sh /backup.sh once
docker compose exec backup sh /restore-check.sh /backups/<newest folder>
```
`restore-check.sh` checks the checksums, restores every database into a separate copy named `restorecheck_<name>`
(never over the live one), compares the row count of every table with the live database, and checks that every
uploaded file the restored database points to is in the archive with the SHA-256 taken when it was uploaded. The copies
are dropped afterwards (`KEEP=1` keeps them for a look). It ends with "Restore check passed" or says what is wrong.

Drill done on 17 Dec 2026 on the development server, with four garages (demo, loadtest, greenauto, paintcorner) and the
control database: every database restored, 73 tables in each garage with the same row counts as live, 24 uploaded files
all present with matching checksums. A backup with one byte changed was refused at the checksum step.

## Restoring for real

1. Stop the app so nothing is written while restoring: `docker compose stop app`.
2. Check the backup first with `restore-check.sh` as above.
3. For each database to bring back, as the owning login:
   ```bash
   docker compose exec backup sh -c 'dropdb vw_greenauto && createdb vw_greenauto && pg_restore -d vw_greenauto --no-owner /backups/<folder>/vw_greenauto.dump'
   ```
   Restore `velkora_control` the same way if the garage list was lost.
4. Files: unpack `files.tar.gz` into the files volume (`tar -C /app/data/files -xzf files.tar.gz`, from a container that
   has both volumes mounted).
5. Start the app: `docker compose start app`. At start up it upgrades the databases if needed and gives the app login
   its rights again.
6. Sign in and check the newest jobs and invoices. Tell the garage what time the data is from; work entered after that
   time has to be entered again.
