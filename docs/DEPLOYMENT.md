# Deployment

## Trial on Render

For a short trial before the DigitalOcean server. `render.yaml` in the repository root sets up, in Singapore:
the app (Starter, 7 USD a month), a 1 GB disk for uploaded files, and Postgres 16 (the smallest paid size).
Free instances are not used: a free web service can't keep uploaded files, sleeps after 15 idle minutes,
and a free database is deleted after 30 days.

1. Render dashboard, New, Blueprint. Connect GitHub and pick the WorkshopDesk repository, branch main. Apply.
2. Wait for the first deploy to finish. The service page shows its address, for example
   `https://workshop-desk-ab12.onrender.com`.
3. Open the service's Shell tab and create the garage, using that address without https://:
   ```bash
   VW_OWNER_PASSWORD='a long password' dotnet /app/Velkora.Workshop.Api.dll tenant-add --slug greenauto \
     --name "Green Auto Lanka" --hosts workshop-desk-ab12.onrender.com --owner-user owner --owner-name "Owner"
   ```
4. Open the address within a minute, sign in as owner, then fill in Settings, insurers and staff logins.

Updates: auto deploy is off. Push to GitHub, wait for the Check on GitHub to go green, then Manual Deploy on the service.
The app migrates the database at start.

Environment, once: on the service's Environment page add `Proxy__TrustedNetworks` with the value `0.0.0.0/0,::/0`
(render.yaml has it, but a Blueprint applied before 1.7.2 does not). Render's proxy is the only way into the service, so
its forwarded client address can be believed. Without it the app sees every visitor as the proxy, and the sign in limit
of 10 tries a minute is shared by everyone at the garage.

On Render the app and the database upgrades use one login, the one Render made. That is accepted for the trial; the own
server below uses two.

### Velkora support login

For maintenance and checks, Velkora has its own login at each garage. In the service's Shell tab:
```bash
dotnet /app/Velkora.Workshop.Api.dll support-login --slug greenauto
```
It makes the login `velkora.support` (position: system administrator) or, if it is there already, gives it a new
password and signs it out everywhere. The password is printed once. The garage sees the login in Settings marked
Velkora support and everything it does is in the activity log. Run the command again whenever the password is lost;
there is no other way to get it.

The owner can switch the login off or delete it. The command then refuses, says so, and changes nothing. Ask the owner
first; with his agreement run it with `--reactivate`, which is written to the activity log as a reactivation. Logins
made by the support login stay after it is switched off; the activity log shows who made each one.
A custom domain added in Render later needs `tenant-hosts --slug greenauto --hosts <render address>,<domain>`.

Moving to DigitalOcean: dump `velkora_control` and `vw_greenauto` with pg_dump (allow your IP on the database's
Networking page first), restore them on the new server, and copy the files folder from the disk (`/var/data/files`).
Then point the garage at its new address with tenant-hosts.

## Own server

Target: one Linux server (DigitalOcean Singapore, 2 vCPU, 4 GB to start), Docker, Cloudflare Tunnel.

1. Install Docker and the Cloudflare Tunnel connector on the server.
2. Copy `deploy/` to the server, copy `.env.example` to `.env`, set long random `DB_PASSWORD` and `APP_DB_PASSWORD`
   (different from each other).
3. Build and start: `docker compose up -d --build`. The app listens on 127.0.0.1:8080 only.
4. Create each garage:
   ```bash
   docker compose exec -e VW_OWNER_PASSWORD='...' app dotnet Velkora.Workshop.Api.dll tenant-add \
     --slug greenauto --name "Green Auto Lanka" --hosts greenauto.velkora.lk --owner-user owner --owner-name "Owner"
   ```
5. Point `greenauto.velkora.lk` and `paintcorner.velkora.lk` at the tunnel.
6. Sign in as the owner, change the password, fill in Settings, add insurers and staff logins.

Connections: each garage's app holds at most 20 database connections at once (`TenantOptions.DefaultPoolSize`); when
all are busy a request waits for one instead of failing. The compose file sets Postgres `max_connections` to 200, which
covers 9 garages. Raise it, or lower the pool with `Maximum Pool Size` in the server connection string, before adding more.

Two database logins: `velkora` owns the databases. The app uses it only at start up and in the commands above, to
create and upgrade databases and to give `velkora_app` its rights. Every request runs as `velkora_app`, which can read
and write rows but owns nothing, so it can't change or drop a table or switch off the guards on the history tables.
On a new server the `db` service makes `velkora_app` the first time it starts (`initdb/10-app-login.sh`). On a server
whose database volume already exists, make it once by hand, then restart the app:
```bash
docker compose exec db psql -U velkora -d postgres -c "CREATE ROLE velkora_app LOGIN PASSWORD 'the APP_DB_PASSWORD' NOSUPERUSER NOCREATEDB NOCREATEROLE"
docker compose restart app
```

Backups: the `backup` service writes every database and the uploaded files to the `backups` volume each night and keeps
14 days. See BACKUP_RECOVERY.md for checking a backup and restoring one. Copy the backups volume off the server too;
a backup on the same disk does not survive the loss of the server.

Updating: run a backup first (`docker compose exec backup sh /backup.sh once`), then `docker compose up -d --build`.
The app migrates every garage database at start up before taking requests. Roll back by restoring that backup and
starting the previous image.

Support login on the own server: `docker compose exec app dotnet Velkora.Workshop.Api.dll support-login --slug greenauto`.

Not ready for go-live yet: off-site copies of the backups and owner two-step sign in (see SECURITY.md).
