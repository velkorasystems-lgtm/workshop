# Architecture

## Shape

One ASP.NET Core application (a modular monolith) on one Linux server, with PostgreSQL on the same
server. The React web app is built into `wwwroot` and served by the same application, so there is one
container to run. HTTPS is handled by Cloudflare Tunnel or nginx in front of it.

```
Browser (PC, tablet, phone)
   |  HTTPS
Cloudflare / nginx
   |  HTTP on 127.0.0.1:8080
Workshop Desk app  ---->  PostgreSQL
                           velkora_control     list of garages and their host names
                           vw_greenauto        one database per garage
                           vw_paintcorner
```

## Garages (tenants)

- Every request is matched to a garage by its host name (`greenauto.velkora.lk`). The list lives in
  the `velkora_control` database and is cached for one minute.
- Each garage has its own database with the same schema. Code never chooses a database from anything
  the browser sends except the host name, and an unknown host gets nothing.
- Sessions are stored in the garage's own database, so a session from one garage is meaningless at another.
- New garages are created with `dotnet Velkora.Workshop.Api.dll tenant-add ...`. At start up the app
  migrates the control database and every garage database before taking requests.

## Layers

- `Velkora.Workshop.Core` holds the entities, rules and services. It has no web code, so it can be
  tested on its own. Every service method takes the signed in user (`Actor`) and checks permission itself.
- `Velkora.Workshop.Api` maps HTTP to the services, sets cookies, handles errors and serves the web app.
  It never returns entities directly, only the records in `Dtos.cs`.
- `web/` is a React app. It shows or hides buttons by permission for convenience only; the API decides.

## Money

- `decimal` everywhere, stored as `numeric(14,2)`; quantities as `numeric(14,4)`.
- Rounded half away from zero, at line level only (`Money.Round`).
- `EstimateCalculator.Summarise` is the only place approved amounts are worked out. The job card, the
  estimate screen and (later) invoices all call it. A test checks that the section breakdown adds up to
  the insurer total to the rupee.

## Assessor revisions

- An estimate (main or supplementary) has lines. Each assessor visit is a `Revision` with one decision
  per line, plus any groups allowed as one amount.
- Only one revision can be open at a time. Saving a revision locks it. After that, neither the revision,
  its decisions nor the lines it covers can be changed. This is enforced by the service and again by
  database triggers.
- A new revision starts as a copy of the last locked one, so the front desk only types the changes.
- The approved figure for an estimate is always the latest locked revision. The job total is the sum of
  the main estimate and every supplementary.

## Where a job is, and the work order tick list

- The stage a job is in (with assessor, parts, denting, painting, mechanical, waiting QC, ready) is not
  stored. `WorkTasks.StageOf` works it out each time from the estimate, the "work before approval" flag
  and the work order sections, so it can never disagree with them.
- Each section's tick list comes from `WorkTasks.Build`: repair lines and parts to fit for denting, the
  painted panels on the car diagram for painting, part lines for spare parts, and so on. Lines the
  assessor refused drop off. Only the ticks are stored (`work_tasks_done`), keyed by line or panel.
- A technician login is linked to a staff member. He can tick items and start or finish only the
  sections he is on. QC and reopening stay with the workshop manager.
- Audit rows carry the job they belong to, which feeds the activity list on the job card and the live board.

## Concurrency

- Jobs, estimates and revisions carry PostgreSQL's `xmin` as a version. Saves send the version they
  loaded; if someone else saved first, the second person is told to reload instead of overwriting.
- Job and estimate numbers come from a `counters` row updated inside the same transaction, so two people
  never get the same number and a failed save does not leave a gap.
