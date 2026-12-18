# Workshop Desk

Online job, estimate and assessor system for accident repair garages, by Velkora Systems.
First customers: Green Auto Lanka and Paint Corner. Each garage has its own database.

Current version: 1.7.4 (the front desk keeps the petty cash; paint lines can be typed, the painter's share of each panel on the costing sheet; audit fixes: support login, safer sign in, two database logins, nightly backups with a restore check, checks on GitHub; Green Auto trial amendments: bank accounts and cards, supplier cheques, logins with their own rights, traditional billing for personal and mechanical jobs, repaints as sub jobs, salvage reports, worker advances, the outstanding report by job and shop, hosting on Render for a trial, repaint costing sheet and the painters' share, repaints list, dealer logo on quotations, DR parts refitted when not replaced, early start approved by the workshop manager or owner, files as tiles, bills for each claim and the customer, work order sheets for each team, painter paid per panel, labour per bill on the costing sheet, profit per bill, salvage stock, one job screen, per garage settings, DR supplementary, parts quotation in the dealer's name, DR parts wait for the assessor, garage job numbers, purchase orders, petty cash, DR lines on the invoice, parts quotation to the assessor and his allowed prices, jobs with several kinds of work and claims, one page job opening with check-in, webcam capture,
estimates and assessor revisions, work orders filled from the estimate,
workshop and live boards, purchasing, stores, paint mixing, costing, invoices, receipts, expenses, job finance and the
JOB DETAILS Excel export).
See `docs/CHANGELOG.md` for what works today and `docs/TECHNICAL_DEBT.md` for what is still open.

## Layout

```
src/Velkora.Workshop.Core   business rules, calculations, data access (no web code)
src/Velkora.Workshop.Api    ASP.NET Core API, serves the web app from wwwroot
tests/Velkora.Workshop.Tests unit tests and tests against a real PostgreSQL
web/                        React and TypeScript web app (Vite)
tools/car_diagrams.py       generates the car diagrams in web/src/assets/bodies.json
deploy/                     docker compose for the server
docs/                       architecture, database, security, testing, deployment
```

## Running it on a development machine

Needs .NET SDK 10, Node 22 and PostgreSQL 16. Commands are the same on Windows (PowerShell) and Linux,
except where a PowerShell line is shown.

```bash
# 1. Build the web app once. It is copied into the API, so everything runs on one port.
cd web
npm install
npm run build
cd ..

# 2. Tell the app how to reach your PostgreSQL (stored in your user profile, never in the repo)
cd src/Velkora.Workshop.Api
dotnet user-secrets set "Tenancy:Server" "Host=localhost;Port=5432;Username=postgres;Password=YOUR_PASSWORD"

# 3. Create a garage, once. The owner's first password comes from an environment variable.
#    Linux:      VW_OWNER_PASSWORD='choose-a-password' dotnet run -- tenant-add ...
#    PowerShell: $env:VW_OWNER_PASSWORD="choose-a-password"; dotnet run -- tenant-add ...
dotnet run -- tenant-add --slug greenauto --name "Green Auto Lanka" --hosts greenauto.localhost --owner-user owner --owner-name "Owner"

# 4. Start it, then open http://greenauto.localhost:5080 and sign in as "owner"
dotnet run
```

The garage is found from the host name, so always open the app through a host that was given to
`tenant-add`. Browsers send `*.localhost` to your own machine, so `greenauto.localhost` works with no setup.
A second garage is another `tenant-add` with its own slug and host, for example `paintcorner.localhost`.

Database changes are applied to every garage when the app starts. Stop it with Ctrl C.

While changing the web app, run `npm run dev` in `web/` as well and open http://greenauto.localhost:5173.
That page reloads on every save and sends `/api` to the app on port 5080.

## Demo data

`tools/demo-data.mjs` fills an empty garage with made-up jobs, estimates, assessor revisions, work orders,
parts, stock, paint mixes, costing sheets typed in by the store keeper and locked by the workshop manager, a repaint, opening stock,
customer's own work on one job, a second insurance claim on one job, an insurance and mechanical job left with check-in
incomplete, a commission paid on one job, a regular customer with two vehicles, job expenses (one
charged, one free), letters to insurers, invoices, receipts and expenses, so every screen has something to show. It signs in
as the owner and goes through the same API as the web app, so the normal rules, ledger and audit log apply.

Use a separate demo garage, never one with real records. The script stops if the garage already has jobs.

```bash
cd src/Velkora.Workshop.Api
# PowerShell: $env:VW_OWNER_PASSWORD="choose-a-password"; dotnet run -- tenant-add ...
VW_OWNER_PASSWORD='choose-a-password' dotnet run -- tenant-add --slug demo --name "Green Auto Lanka" --hosts demo.localhost --owner-user owner --owner-name "Owner"
dotnet run
# in a second window, from the repository folder:
node tools/demo-data.mjs --host demo.localhost --password "choose-a-password" --brand tools/demo/greenauto
```

Then open http://demo.localhost:5080. `dotnet run -- tenant-list` shows every garage, its address and its owner's
login, if you are not sure which garage you are looking at. The owner's name comes from `--owner-name` when the
garage was made; the demo script does not change it. The script prints the staff logins it made (front desk, workshop manager,
purchasing, stores, accounts, a service advisor and `admin` with every right; technicians do not sign in at this garage), all with the password `Demo#2026desk`. `--brand` is optional: a folder with `logo.png`, `letterhead-top.png` and
`letterhead-bottom.png`, uploaded to the three picture slots in Settings. `tools/demo/greenauto` has Green Auto Lanka's.

Vehicle in dates, expenses, bills and cheques are spread over the last two weeks. Status changes, invoices and
the activity list show the time the script ran, because the app records those as they happen. The paint formulas
in `tools/demo/paint-formulas.xlsx` are invented and must not be used to mix real paint.

## Tests

```bash
# needs PostgreSQL. PowerShell: $env:VW_TEST_SERVER="Host=localhost;Username=postgres;Password=YOUR_PASSWORD"
dotnet test
cd web && npm run typecheck
```

The database tests create throw-away garages and drop them afterwards.

## Production

See `docs/DEPLOYMENT.md`.

## What is not protected yet

Read `docs/SECURITY.md`. In short: HTTPS is done by the proxy in front of the app, garage databases
share one PostgreSQL login, and file storage, backups and two-step sign in for the owner are not built yet.
