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

Updates: auto deploy is off. Push to GitHub, then Manual Deploy on the service. The app migrates the database at start.
A custom domain added in Render later needs `tenant-hosts --slug greenauto --hosts <render address>,<domain>`.

Moving to DigitalOcean: dump `velkora_control` and `vw_greenauto` with pg_dump (allow your IP on the database's
Networking page first), restore them on the new server, and copy the files folder from the disk (`/var/data/files`).
Then point the garage at its new address with tenant-hosts.

## Own server

Target: one Linux server (DigitalOcean Singapore, 2 vCPU, 4 GB to start), Docker, Cloudflare Tunnel.

1. Install Docker and the Cloudflare Tunnel connector on the server.
2. Copy `deploy/` to the server, copy `.env.example` to `.env`, set a long random `DB_PASSWORD`.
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

Updating: back up every database, then `docker compose up -d --build`. The app migrates every garage
database at start up before taking requests. Roll back by restoring the backup and starting the previous image.

Not ready for go-live yet: backups, per garage database roles and owner two-step sign in (see SECURITY.md).
