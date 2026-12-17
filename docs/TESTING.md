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

## Not done yet

- The claude-security scan has not been run on 1.7.0.

- Tests on a phone and a tablet.
