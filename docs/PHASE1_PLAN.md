# Phase 1 build plan

Phase 1 is everything in the approved proposal and quotation except attendance and payroll (Phase 2).
Each milestone is committed and pushed when its tests pass.

| Milestone | Contents | State |
|---|---|---|
| M1 | Garages, sign in, jobs, estimates, assessor revisions, supplementaries, car diagram | Done (0.1.x) |
| M2 | Back buttons, staff list, work orders with sections and technicians, logo upload, printed estimate, assessor sheet and work order | Done (0.2.0) |
| M3 | Job documents with checklist, vehicle inventory check-in, office PC backup agent | Done (0.3.0) |
| UI | Screens matched to the proposal previews: menu, home, job card, new job, work order, workshop board, live board, phone view | Done (0.4.0) |
| M4 | Accounts ledger, suppliers, purchasing with approved price, target margin, bills and the duplicate bill guard, supplier payments | Done (0.5.0). Ledger screens come with M6 |
| M5 | Stores and stock ledger, GRN and allocation, paint mixing with formula import, costing sheets with handover, job amounts for workers | Done (0.6.0) |
| M6 | Combined invoices, customer bills, advances, receipts, cheques, deductions, credit notes, expenses and wages, outstanding, reports | Done (0.7.0) |
| M7 | SMS, 6 month document clean up, owner two-step sign in, database role per garage, backups, security review, deployment | |

## Decisions taken (change only with the owner's agreement)

Accounting
- Double entry ledger inside each garage database. Every money and stock event posts a balanced journal entry.
  Entries are never edited; mistakes are reversed. Reports read only the ledger.
- Chart of accounts created with each garage (codes 1000 to 5999), the owner can add expense accounts.
- Parts bought for a job: bill puts them into stock (Dr Stock, Cr Supplier or Cash); allocation to the job moves
  the cost to the job (Dr Parts cost, Cr Stock). Materials and paint the same way through store issues.
- Income is posted when an invoice is issued (Dr Receivable, Cr Income). Customer advances are a liability
  until applied to the customer's bill.
- Job profit = income posted against the job minus costs posted against the job. Owner only.
- Insurer deductions (paid less than invoiced) are posted to a deduction expense with the reason.
- VAT: off by default, rate and registration in settings. When on, invoices show VAT separately and post to VAT payable.

Numbering (gapless per garage, per year): jobs per type `INS/2026/12/00001`, estimates `EST2026/000001`,
invoices `INV2026/000001`, customer bills `CB2026/000001`, receipts `RC2026/000001`, credit notes `CN2026/000001`.

Purchasing
- Each approved spare part line becomes a part to buy, with the approved price and a target price
  (approved less the target margin, 20% by default).
- A supplier bill number can exist only once per supplier. Entering it again shows the job it was used on.
- A bill can be paid only up to its balance.

Paint
- Machines, 20 or so base paints per machine with price per kg and stock, formulas per colour code as grams per
  base for 1000 g. Formulas import from Excel in a template; the template will be adjusted to the garages' files.
- A mix records the formula, grams, price of each base on the day, and a machine use charge per gram.
- Refill forecast from the last 30 days of use.

Documents
- Files stored outside the database (local disk on the server for now, Cloudflare R2 when deployed).
- Every file has a SHA-256 hash. The office PC agent downloads each file into a folder named
  `<job number> <vehicle number> <model>`, checks the hash, then confirms. Files are removed from the server
  only after confirmation, and only 6 months after the job is closed and fully paid.

Workers
- Phase 1 keeps a staff list (name, trade). The workshop manager sets job amounts for tinkers and mechanics,
  painters earn per painted panel from the rate table. These amounts are owed to the worker (wages payable)
  and paid through Expenses and wages. Phase 2 adds attendance, monthly salaries and payroll.

Waiting on the garages: document formats, logos, job number series, paint formula files, SMS provider.
