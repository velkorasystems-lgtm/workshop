# Audit and plan for 1.1.0

Written on 27 Nov 2026 before any 1.1.0 change, from the code at commit b33dca6 (1.0.1). It compares the system with
Green Auto Lanka's update note (GreenAuto_update.pdf), the enhancement brief that came with it, and Green Auto's own
monthly Excel workbook (JOB DETAILS sheet). The last section is updated at release with what was actually done.

## 1. What is there today

| Area | Where | State |
|---|---|---|
| Garages and hosting | `Api/Program.cs`, `TenantRegistry` | One database per garage, chosen by host name only |
| Sign in and sessions | `AuthService` | PBKDF2 (ASP.NET Core hasher, 100,000 rounds), server side sessions, 7 day cap, growing lock out after failed attempts, sign in rate limit |
| Permissions | `Rules/Permissions.cs` | Fixed matrix per role, checked in every service method. Service Advisor role exists (jobs and estimates, no money) |
| Customers and vehicles | `JobService`, `CustomerService` | Customer has many vehicles, vehicle has many jobs. Regular customers reused by name and phone |
| Jobs | `JobService`, `JobQueries`, `WorkTasks` | One job type per job (insurance, personal, mechanical, repaint). Stage worked out, never typed |
| Claims | `EstimateService` | Main claim plus further claims per job (1.0.0), each with its own supplementaries, revisions and insurer invoice |
| Estimates and assessor | `EstimateService`, `EstimateCalculator` | Six sections, codes (allowed, DR, US, NN, OA with percentage, and others), immutable locked revisions enforced by triggers, groups, work before approval flag |
| Work order | `WorkOrderService`, `WorkTasks` | Sections chosen by hand; tick list built from estimate lines; paint pay from the car diagram (full and touch up rates) |
| Purchasing | `PurchasingService` | Shop quotes, purchase, bills, GRN, allocation, owner approval above the approved price |
| Stores and paint | `StoresService`, `PaintService` | Ledger of movements with moving average cost, opening stock, rate change, paint mixes by formula |
| Costing sheet | `CostingService`, `CostSheetDefaults` | Garage's CarConnect rows, typed in, locked by a second person; lock moves stock and writes worker pay |
| Money | `MoneyService`, `Ledger` | Double entry, invoices per claim, one customer bill, receipts, advances, cheques with bounce, insurer deductions, credit notes, expenses, job expenses |
| Finance | `FinanceService` | Income statement, cash flow, balance sheet, profit by job |
| Documents | `DocumentService` | Type sniffed from the bytes, 15 MB cap, server generated names, private storage, audit on upload and delete |

## 2. Findings

Security
- Good: parameterised queries only (EF Core), CSRF header plus origin check on every write, HttpOnly and SameSite cookies,
  security headers with a strict content policy, permission checks inside services, tenant chosen by host only.
- Open: owner two step sign in not built (already on the debt list). Document downloads are not logged. A document can be
  deleted but not replaced with its history kept.

Data integrity
- Good: money in `numeric(14,2)`, locked revisions protected by triggers, row versions on the busy records, every
  posting balanced, stock only through movements.
- Open: a job can only have one type, so a job with insurance and personal work is recorded as one or the other.

Workflow gaps against the client's note
- Job creation is four steps; the client wants one page with row sections and the check-in in the same place.
- Only one job type can be picked; the client wants insurance, personal and mechanical together.
- Claims after the first can only be added from the job card, not while opening the job.
- Skipping the inventory sheet gives no warning on the job card beyond the step list.
- Documents can only be attached from a file; the garage will scan with a stand webcam.
- The job card is one long page with a long step list including QC; the client wants tabs, fewer steps and no QC.
- The signed amended estimate is uploaded as a general document, not tied to the revision it belongs to.
- Work order sections are chosen by hand; the client wants them filled from the estimate.
- Commission has no expense category; the Finance page shows profit by job but not the full approved against actual view
  for one job; there is no export in the garage's JOB DETAILS layout.
- Invoices do not say when a bill is above what the assessor approved.
- The workshop board columns and cards are uneven.

Duplicate logic found
- Approved amounts per work section are worked out in `WorkOrderService` and again in `FinanceService`. 1.1.0 moves the
  job level figures into one `JobFinanceService` used by both the Finance page and the Excel export.

## 3. Decisions

- QC is removed from the workflow. A work order section ends at Done; billing opens when every section is Done (the owner
  can still bill early with a reason). Sections already marked "QC passed" count as Done. Confirmed by Maleesha, 27 Nov.
- Insurance other consumables: the assessor approves an amount like any line; when he writes OA, the existing Owner's
  Account code splits it (50% by default). No new split rule. Confirmed by Maleesha, 27 Nov.
- Commission is recorded as a job expense (category Commission, job cost only, never billed). No commission rates or
  automatic calculations, as agreed with the garage.
- A job keeps one main type for its job number prefix (insurance if any claim, else personal, else mechanical) and gains
  a set of categories for filters, required documents and the steps shown.

## 4. Plan, in order

1. Remove QC; billing gate on Done.
2. Job categories and claims at job creation.
3. One page job creation with check-in, inventory sheet print and upload or webcam capture; incomplete check-in warning.
4. Tabbed job workspace with fewer steps; signed assessor sheet per revision; work order sections filled from estimates;
   "approval not granted" on work started before approval.
5. One job finance service; Finance job view; Commission category; JOB DETAILS Excel export; approved amount note on invoices.
6. Workshop board layout and filters.
7. Documents replaced with history, downloads logged; salvage report.
8. Migration, tests, demo data, documents, release.

Not in 1.1.0, kept on the debt list: owner two step sign in, crop on webcam capture, commission calculation rules.

## 5. What was done

Every item in the plan was built. Owner two step sign in, crop on webcam capture and commission rules were left out as
planned. Document downloads are now logged.

Kept working as before: job numbers and prefixes, one invoice per claim and one customer bill per job, the assessor
revision flow and its locks, the ledger, the costing sheet, payroll, stores, purchasing and paint mixing. The old new job
step pages redirect to the new page. The printed work order keeps its QC column for the paper.

### Who can do the new things

| Action | Owner | Workshop manager | Service advisor | Front desk | Purchasing | Store keeper | Accounts | Technician |
|---|---|---|---|---|---|---|---|---|
| Open a job, tick kinds of work, add claims | Yes | Yes | Yes | Yes | No | No | No | No |
| Attach a document or take a photo | Yes | Yes | Yes | Yes | Yes | Yes | Yes | Yes |
| Replace a document | Yes | Yes | Yes | Yes | No | No | No | No |
| Mark a work order section done | Yes | Yes | No | No | No | No | No | Only a section he is on |
| Reopen a done section | Yes | Yes | No | No | No | No | No | No |
| Job finance and JOB DETAILS export | Yes | No | No | No | No | No | No | No |
| Record a commission (expense) | Yes | No | No | No | No | No | Yes | No |

The services check these rights; hiding a button on screen is not the check. The exact list for each position is in
`Permissions.cs`.

### Workflow after the update

1. Front desk opens the job: customer, vehicle, kinds of work, claims, advisor, promised date.
2. Check-in: print the sheet, check the car with the customer, attach the signed sheet (file or webcam). It can be left
   for later; the job card shows it as incomplete.
3. Service advisor enters the estimate. The assessor visits; front desk enters the amended amounts and attaches the signed
   sheet to that visit, then locks it.
4. The work order fills itself from the approved lines. Work started before approval is marked on the work order.
5. Parts are quoted (with reference shops) and allocated. Technicians mark their sections done.
6. When every section is done, invoices are made: one per claim, one bill for the customer's share.
7. Receipts. Finance shows the job approved against actual; the month is exported to JOB DETAILS.

### Checks for the garage before using it daily

- Open a job for a returning customer from his phone number, and one for a new customer.
- Open a job with insurance and mechanical work and two claim forms; check both claims show under Claims and estimates.
- Take the inventory sheet with the webcam; skip check-in on another job and finish it later from the job card.
- Lock an assessor visit and attach its signed sheet; check the work order sections appear.
- Mark sections done as a technician and as a manager; check the job moves to ready to bill.
- Record a commission on a job; check it is not on the customer bill and shows under the job's expenses in Finance.
- Export JOB DETAILS for a month and compare a few rows with the garage's own sheet.
- Make a customer bill with an amount above the approved one; check the note on the bill.

### Verification done

- 76 automated tests pass against PostgreSQL 16, including 7 new ones for this update.
- The migration was run on a copy of the 1.0.1 demo data; the existing jobs got the right categories.
- The demo garage was filled again with the updated script and the main screens were checked in a browser at 1440 by 900.
- Not done: a separate security scan of the changed code, and testing with a real webcam (the capture was checked only in
  a headless browser, which has no camera).
