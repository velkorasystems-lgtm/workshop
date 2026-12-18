# Testing

## Automated (dotnet test)

Unit tests (no database):
- The Toyota Raize example from the proposal: revision 2 gives parts 110,000, misc 2,000, remove and refit 9,400,
  repair 23,300, paint 51,000, insurer 195,700 and customer 2,000.
- Section breakdown adds up to the insurer total.
- "ref" lines join the group of the line they point to.
- DR and parts without a price are pending; lines added after the last revision are not assessed.
- OA split always adds up to the line, with rounding cases.
- Revision checks: missing decisions, unknown groups, bad refs, groups with no lines.
- Plate matching, money rounding, who may allow work before approval, profit is owner only.
- Every panel id in the web diagrams is accepted by the server.

Database tests (real PostgreSQL, throw-away garages):
- 20 jobs created at the same moment get 20 different numbers with no gap.
- Accident date required on insurance jobs and not after the vehicle came in.
- A locked revision can't be changed through the service or straight SQL; its lines can't be edited.
- Second visit copies the first, DR becomes US, approved total updates.
- Two people saving the same revision: the second gets a conflict.
- Revision visit dates can't go backwards.
- Audit log rows can't be changed or deleted.
- Sign in locks after five wrong passwords.
- Front desk can't allow work before approval.
- Over HTTP: garage A's session is rejected at garage B, A's job is not visible at B, unknown hosts get 404.

## Browser walkthrough

`tests/e2e/walkthrough.mjs` (needs a running app with the greenauto.localhost garage and Chrome) signs in, opens a job through the form, adds
estimate lines, enters revision 1 through the screen, locks it, enters revision 2, adds a supplementary,
marks panels by clicking the diagram and checks the totals.

## Multi-user and load test

`tests/load/load.mjs` runs against a running app and a garage whose owner password it is given. It creates logins for
six positions, has all seven people work at the same moment (30 jobs opened at once, 20 lines typed into one estimate by
two people, rights checked per login), then runs a mixed load of reads and writes.

1.7.0 on the development machine (2 cores, app, PostgreSQL and the test on the same machine), 24 virtual users for 60
seconds, after the review fixes and with the load garage already holding several earlier runs' data: 6,176 requests,
103 a second, median 183 ms, 95% under 617 ms, 99% under 875 ms, no server errors. The 30 jobs
got 30 different numbers and the estimate kept all 20 lines with different numbers.

## Browser check of 1.7.0

`tests/e2e/v170.mjs` opens every screen changed in 1.7.0 as the owner and saves screenshots: home, job list search,
estimate, parts for the customer's own work, job parties, costing at selling price, settings (accounts, cards, logins and
the rights of one login), cash flow, expenses (advance and salary), the outstanding tabs, stores, staff pay and the old
repaints address. Run on the demo garage and an empty one: no page or console errors.

## Review

An independent review of the 1.7.0 changes found six problems (salvage signing rights, short payment bills mixed with the
job's bill, commission for logins without money rights, selling price after billing, monthly advances, a payment during a
bill revise). All six are fixed, with tests for the first five. The sixth (row lock and the 409 answer) was checked by
reading the code; no automatic test runs two requests at that exact moment.

## Checks of 1.7.2 (17 Dec 2026)

- `dotnet test`: 133 passed, 0 failed. New: a garage set up with two logins and used through the limited one (sign in,
  a job, the catalog shows it owns nothing, reads the control database only and can't write the list of upgrades), a
  plain message when the limited login doesn't exist, a rate and a details change waiting together and the owner's own
  rate settling the waiting one, the support login refused after the owner switched it off or deleted it, the support login (made, marked, switched off by the owner, reset with a new
  password), a store keeper's rate change waiting for the owner and revaluing the stock when approved, a stale customer
  save refused, only the main logo public, the Secure cookie outside development, a forwarded host not picking another
  garage, eight wrong passwords at the same moment all counted, weak passwords refused, a replacement office PC copying
  every file and a switched off PC's key refused.
- Two database logins: the app ran as a limited login (`vw_rt`) with the owning login only for upgrades. The catalog
  showed it owns 0 of 73 tables, can't create in the schema, and has no TRUNCATE or TRIGGER right on audit_log. The load
  test and the browser check below ran on that setup, after the review fixes.
- Load test (tests/load/load.mjs) on that setup: owner plus 6 role logins, 30 jobs opened at once got 30 different
  numbers, 20 estimate lines typed by two people at once all saved, front desk and store keeper refused where they
  should be. 24 users for 60 s: 4,852 requests, 80 a second, median 190 ms, 95% under 949 ms, 99% under 1,224 ms, no
  server errors. The load garage now holds over 800 jobs from earlier runs, on a two core machine running the app and
  the database together.
- Browser check (tests/e2e/v170.mjs): 21 screens, no errors apart from the expected "signed out" answer before sign in.
  The support login signed in and showed in Settings with its mark. Signed out, logo slots 1 and 4 load and the
  letterheads and the dealer's logo (2, 3, 5) answer not found.
- Database upgrade: applied at start up to the four local garages, and to an older copy of the demo garage. Stepped back
  and forward again on a copy with 5 files marked copied by a PC: all 5 went onto that PC's list.
- Restore drill: see BACKUP_RECOVERY.md (four garages and the control database restored, row counts equal, 24 files
  with matching checksums; a damaged backup refused; a backup with one garage's dump missing failed the check; a night
  with the database out of reach left no finished folder and ended with an error).
- Independent review of the 1.7.2 changes: seven problems found (two kinds of waiting stores change sharing one slot,
  backup carrying on after a failed step, restore check not noticing a missing garage, the owner's rate not settling a
  waiting one, support-login switching back on a login the owner switched off, start up failing without a clear message
  when the limited login is missing, the dark menu logo on the sign in page). All seven are fixed. The first, fourth, fifth
  and sixth have tests; the logo was checked in the browser and the two script fixes by running the scripts as above.
- Packages: two advisories found and fixed (SECURITY.md); after the update no vulnerable packages; `npm audit` clean.
- GitHub Check on commit 6e3d386: web build and npm audit, API build, 133 tests passed on PostgreSQL 16, migrations
  match the model, no vulnerable packages, and the gitleaks scan of the whole history (50 commits) found no secrets.
- Not run: the claude-security scan.

## Not done yet

- The claude-security scan has not been run on 1.7.2.

- Tests on a phone and a tablet.
