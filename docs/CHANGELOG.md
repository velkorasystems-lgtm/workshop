# Changelog

## 1.7.4, the front desk keeps the petty cash

- New right, Petty cash: spend from petty cash, top it up from cash in hand or a bank account, put back what is over the
  float, and count it at the end of the day. Nothing else with money: no expense from cash or the bank, no worker pay or
  advances, no commission, no banking, no money reports. Front desk logins have it; accounts too. The owner can give it
  to or take it from any login in Settings
- Petty cash page in the menu: today's petty cash with every top up and every expense, who made it and when, the top up,
  a short form to spend from petty cash (a garage expense or one for a job), and the count. Any earlier day can be opened
- A top up can be any amount, with or without a float set; it starts at what brings petty cash back to the float

## 1.7.3

- Estimate: paint lines are typed like every other section (type, Enter, amount, Enter), with the earlier lines offered
  after two letters. Typing a panel's own name ("BONNET", "FENDER LH, TOUCH UP", "FULL PAINT") still marks that panel
  on the car diagram; anything else is saved as a paint line of its own. The panel list stays next to the box as a
  shortcut, and a paint line's description can be changed later like any other line
- Costing sheet: every painted line is listed under Painting labour. From the workshop manager's note the accountant
  picks the share of the panel the painter is paid: a quarter, a half, three quarters or the full panel (a full paint
  line can count more than one). A click saves it at once, and the amount is the share times the rate per panel. A
  touch up starts at a half, every other line at the full panel. The work order's painting sheet now counts in quarters too

## 1.7.2, fixes from the 1.7.1 audit

Support
- Velkora support login for maintenance and checks, made from the server with `support-login --slug <garage>`. The
  password is printed once; running it again gives a new one and signs the old one out. The garage sees the login in
  Settings marked Velkora support and the owner can switch it off. Everything it does is in the activity log

Sign in and the web
- One message for every failed sign in, so the page doesn't tell a stranger which usernames exist or are resting. A
  resting login's password is not checked. Wrong tries are counted in the database, so tries at the same moment all count
- New passwords need 10 characters and can't be a common one, only digits or a simple run. Existing passwords still work
- Forwarded headers are believed only from the proxy on the same machine or private network, or `Proxy:TrustedNetworks`
  (Render: `0.0.0.0/0,::/0`, in render.yaml). A forwarded host no longer picks the garage
- The sign in cookie is always Secure outside development; HSTS once the garage is reached over HTTPS
- The sign in page can fetch only the two garage logos; letterheads and the dealer's logo need a signed in user

Money and stores
- A store keeper's new cost rate waits for the owner (or someone with the approve right) in Item changes to approve,
  and the stock is revalued when it is approved. The owner's own rate changes apply at once
- Two people editing one customer at once: the later save from an old copy is refused with "Someone else changed this
  customer" instead of silently overwriting

Backups and the database
- Each office PC keeps its own list of copied files, so a replacement PC copies everything; a PC's key can only
  download files it has not copied yet, and every download is logged
- Nightly backup of every garage database and the uploaded files with checksums (`deploy/backup.sh`, the new `backup`
  service in docker-compose.yml, 14 days kept) and a restore drill (`deploy/restore-check.sh`, BACKUP_RECOVERY.md)
- Two database logins on the own server: the owning login upgrades the databases, every request runs as a limited
  login that owns no table (`Tenancy:AdminServer` and `Tenancy:Server`). Render keeps one login for the trial
- Microsoft.Extensions.Identity.Core, EF Core Design and Mvc.Testing 10.0.15 to 10.0.16 for two security advisories
- GitHub Check on every push: builds, all tests on PostgreSQL, migrations match the model, vulnerable packages, secrets

Fixed after an independent review of these changes
- A rate change and a details change for the same item can both wait for approval (they had shared one slot)
- The owner's own rate change settles a store keeper's waiting rate, so approving the old request later can't put the
  older rate back; a waiting rate that is already the item's rate is closed without revaluing
- support-login refuses when the owner switched the support login off or deleted it, unless --reactivate is given
- The support login is not offered in the people pickers (service advisor and the like)
- The dark menu logo shows on the sign in page again
- Starting with a limited database login that doesn't exist yet stops with a plain message saying how to make it
- The limited login can only read the control database and the list of upgrades
- A failed step in the nightly backup fails the whole night (it used to carry on and keep a broken backup); the
  restore check fails when a garage's dump is missing and works on a server where the app's login doesn't exist
- Wrong passwords at the same moment can't leave a shorter rest than the number of tries calls for

Database changes: AuditHardening (users.is_support, stock_item_changes.new_cost, backup_copies filled from the PCs'
earlier copies, a row version on customers) and PendingChangeKinds (one waiting rate and one waiting details change per
item, a row version on item changes).

## 1.7.1, Green Auto trial feedback

- Stores: every item needs a selling price. Items made earlier without one show "Not set" in red with a note above the
  list, and a personal or mechanical job's bill waits until every item used on its costing sheet has a price
- Stores: the unit is how an item is counted (pcs, L, kg, rolls) and is offered from a list. A number typed as the unit is
  refused, so a quantity can't end up in the unit box again. The quantity box is now called Opening stock (quantity)
- Job number first, then the vehicle number with the model under it, on Profit by job, Purchasing, Estimates and the
  Home vehicle list, the same as Job cards
- Home: the personal jobs block sits right under the day's totals
- Amounts with cents always show two places (42,377.30, not 42,377.3)
- Estimate: the sections are offered as Body repair (denting) and Mechanical repair, so work like a gear box service
  goes on the work order's mechanical repair sheet, not denting and fitting. A line typed in the wrong section can be
  moved with Change line until the assessor has seen it; the work order gains the section it needs

## 1.7.0, Green Auto trial amendments

Estimates and assessor
- Everything typed is kept in block letters. Miscellaneous lines have a basis (MR, RC) like parts. A line's description,
  basis and price can be changed after entry by double clicking it
- Estimate entry is inline: type the description, Enter, the amount, Enter, and the cursor is back on the next description
- An owner's account share can be borne by the garage: it shows on the customer's bill and comes off as a discount
- An owner's account part waits for its price and the customer pays his percentage of the allowed price. A part the
  assessor priced at his visit skips the quotation
- The signed assessor sheet can have several pages
- Typed text suggests what was typed before after two letters (expenses, labour, shops, buyers, makes, addresses and more)

Invoices
- Grouped items show as one line with one amount. Supplementaries approved after the invoice go on the unpaid invoice,
  or on a supplementary invoice once money has come in, marked SUP
- A part the customer brings on an insurance claim: the insurer pays the allowed amount and what the garage gives the
  customer is set off against his bill
- Insurer short payments: each deduction has a reason and says whether the customer pays it (a customer bill is made
  for it) or the garage bears it
- A customer's bill can go to whoever pays it for him (a company, a rent a car). The agent who brought a job and the
  commission agreed are kept on the job and show as owed until paid
- The insurer is invoiced for a claim with parts only after the signed salvage report is uploaded. The owner can invoice
  without it with a reason

Personal and mechanical jobs
- Billed the traditional way: no assessor and no quotation. Each part is bought at a selling price the garage types, or
  the customer brings it and only the fitting is charged. GRN and allocation stay as they are
- Stores items have a selling price. On a job with no claim, the materials on the costing sheet at their selling price
  replace the estimate's miscellaneous, and the customer's bill waits for the costing sheet to be locked
- The work order has Mechanical repair as its own section; mechanical jobs show it in place of denting and fitting

Repaints
- A repaint is a sub job of the first job, numbered after it (GAL/INS/1245/R1). It has no estimate: the panels are picked
  on the diagram. It can start only after the first job's costing sheet is entered. The Repaints page is gone; the job
  card has a Repaints tab and job cards with repaints are flagged in the list. The repaint costing and the painters'
  share work as before

Parts and stores
- Salvage report: choose the replaced parts the insurer asked for, print the report on the letterhead, upload the signed
  copy
- Shop bills can be paid by cheque with its number and date; cheques written stay open until marked cleared (the bank
  pays) or cancelled (the shop is owed again)
- A change to a stores item by anyone but the owner waits for his approval

Money
- Several bank accounts, debit cards (paid from an account) and credit cards (owed on the card until its bill is paid
  from a bank account). Only the last four digits of a card are kept
- Petty cash is topped up from cash in hand or a bank account, and counted at the end of the day; a difference needs a
  reason and is posted to petty cash short or over
- Worker advances: paid before a job is finished or the month is up, taken off the next job pay or salary. Each worker
  is paid per job or monthly
- Outstanding is laid out like the garage's arrears sheet: a summary, what to receive by who pays, spare parts to pay by
  job and shop, materials to pay by shop and month, cheques to pay and agents' commission. Each part exports to CSV
- Home shows what customers still owe on personal mechanical jobs, personal paint and denting jobs and the customer's
  share on claims, and this month's jobs and profit by kind of job

Logins
- The owner ticks what each login can do, on top of or below its position. Managing logins stays with the owner and the
  administrator. The owner sets a new password when someone forgets (passwords are never shown) and deletes logins
  (their name stays on the work they did). Everyone can change their own password

Prints
- No vehicle model on printed documents except the insurer letters and the parts quotation. The customer's mobile is on
  its own line. The parts quotation carries the Auto Zone heading and shows the rate in small type before the item when
  the quantity is more than one

Database: migrations BlockLetters, InvoiceGroupItems, OaBorneSupplementaryOwnParts, BankAccountsCardsCheques, CreditCards,
UserAccess, TraditionalPricing, SalvageReports, WorkerAdvances, PartiesShortPayments and ShortPaymentBills. Tested on a
copy of the demo garage's database.

Fixed after an independent review of 1.7.0
- Signing a salvage report needs the right to make one, and one signed copy can be linked to one report only
- A bill made for an insurer short payment stands apart from the job's own customer bill: advances, the job's bill and
  its revisions ignore it
- Someone who doesn't see money can change who the bill goes to without touching the agent's commission
- A part's selling price can't change once it is on the customer's bill, and the job's figures use what was billed
- A monthly worker's advance comes off his salary only, never off job pay
- A payment recorded while the bill is being revised waits for the revise; a clash of two saves answers "changed at the
  same time" instead of an error number

## 1.6.1, hosting on Render for a trial

- The database connection can be given as a URL (postgresql://user:password@host/database), the form Render and other
  hosting services give. The URL's database is then used to create the garage databases, since a managed server may
  not let the app use the "postgres" database
- New command tenant-hosts changes the addresses a garage opens on, for example when it moves to its own domain.
  tenant-list now shows every address instead of a local test address
- Docker image: uploaded files live under Files__Root (/app/data/files by default). The image starts through
  start.sh, which makes that folder writable when a disk is mounted on it and then runs the app as the non-root app
  user. The health check that called wget (not in the image) is removed; Render and compose check /api/health
- docker-compose keeps uploaded files in their own volume. Before this, files were inside the container and would have
  been lost when it was rebuilt
- render.yaml: a Blueprint for a trial on Render (Singapore): the app, a 1 GB disk for files and a Postgres 16 database

## 1.6.0, repaint costing and the painters' share, files and the dealer logo

- Repaint costing sheet: a repaint has its own sheet on its Costing tab. The accountant types the quantity of each
  stores item the repaint used; saving takes the items out of stores at once (and puts back anything counted too high
  when he saves again). Paint mixed for the repaint on the Paint mixing page is counted too. The ordinary costing sheet
  is no longer used for repaints
- The painter is not paid for a repaint. The workshop manager or the owner decides how much of the material cost the
  painters of the first job bear, from nothing to all of it. It is split by their shares on the first job's painting
  section and taken from what they are owed; whatever is left comes off their next pay when a costing sheet is locked.
  Once decided, the sheet is closed. The owner can let off what is still to come
- Repaints page (under Parts and stores): every repaint, its material cost, what the painters bear, what has come off
  their pay, and the garage's loss
- Home page: a repaint sheet to enter shows for the accountant, and a repaint waiting for a decision shows for the
  workshop manager and the owner
- Staff and payroll, worker pay: a Repaints column shows what came off each painter and what is still to come off
- Files: photos show as tiles; PDFs and other files show as a list under them
- Parts quotation: the dealer's logo (Auto Zone Lanka) prints at the top of the dealer's details. It is added in
  Settings with the other pictures, as Dealer logo
- Wording: activity on the live board now reads in plain words for the early start, panels and salvage; the Staff page
  shows technicians' pay as "Per job, from the costing sheet"; the bar on the check-in and diagram pages uses the job
  tab names
- Database: migrations RepaintSheetAndDeductions and QuoteLogoSlot

## 1.5.1, after the DR decision, starting early on approval, files as tiles

- DR parts after the assessor decides them: the DR mark and "waiting" leave the work order and the line is ordinary
  work. A DR part he allows is bought and fitted as usual. A DR part he marks use same, not necessary or not approved
  is not bought or charged, and the work order now keeps a line to refit it ("Refit Front bumper, use same"), since it
  was already taken off. Before, it dropped off the work order
- Starting work before the assessor's approval: whoever handles the job asks for it on the Work order tab, writing
  whose word it is and how it was given. The workshop manager or the owner approves or declines it there; they can
  also allow it at once or stop it later. Waiting requests show on their home page. It clears by itself when the
  assessor decides every line of the main estimate
- The Overview no longer has the car diagram or the early start. The car diagram is on the Claims tab, beside the
  estimate the service advisor writes, with a button to mark or change panels
- Files: documents show as tiles grouped by kind. Photos show the picture; PDFs show a document tile. Click to open
- Printed work order: the car diagram lies sideways under the details, as large as the sheet allows, with a colour key.
  Each team's sheet stays on one A4 page
- Database: migration WorkStartRequest

## 1.5.0, bills on every job, the new work order, labour on the costing sheet and salvage

A job can hold several bills: one for each insurance claim and one for the customer's own work. Every estimate belongs
to exactly one of them, and the work order, quotations, costing, invoices and profit all use the same rule.

- Work order: every line shows its bill (Claim 1, Claim 2, Customer) in its own colour when the job has more than one.
  Lines still waiting for the assessor are marked waiting; DR lines are highlighted as before
- Printed work order: one sheet for each team (denting and fitting, painting, mechanical). Each sheet has the job,
  vehicle, customer, service advisor and the date needed, the claims with their insurer and claim number, every line
  with its bill, Done and QC boxes, a labour box per bill for the workshop manager to write in, comments and three
  signatures (the technician, the service advisor and the workshop manager)
- Painter's pay is counted in panels: a paint line is one panel and a touch-up half, unless the workshop manager or
  the accountant counts it otherwise on the work order's painting sheet (in halves, up to 10). The rate is 2,500 a
  panel, set in Settings; a job can have its own rate. Pay is worked out for each bill
- Labour amounts are no longer typed on the work order. The workshop manager writes them on his paper; the accountant
  types them on the costing sheet, a line for each piece of work, with its bill and, when he names one, the person
  paid. A line with no person goes to the people on that section by their shares. Shares are set on the work order
  when two or more share a section
- The accountant can now type the costing sheet. Someone else still checks and locks it
- Costing quantities can be typed as the paper has them, for example 100+150+1000
- Locking the costing sheet writes each person's pay from the same figures the sheet shows. A section with an amount
  and nobody to pay can't be locked
- Profit for each bill: approved amount, labour, materials, parts, expenses, cost and profit. Parts go to the bill of
  the line they were bought for; labour as entered per bill; materials, outside work and expenses by the panels
  painted on each bill (by approved value when nothing was painted). The bills add up to the job to the cent
- Salvage: old parts kept after a repair are listed in Stores and on the job. The store keeper adds and scraps them;
  a sale needs the right to take money and is booked as the garage's income (Salvage parts sold), never the job's.
  The parts cost nothing, so there is no stock value. Only the owner can put a sold or scrapped part back, and a sale
  is then reversed in the books
- Invoices: lines still waiting for the assessor stop every invoice, the owner's too. A quotation holds one claim's
  parts only
- Job screen: tabs are Overview (with the check-in), Claims, DR, Parts, Work order, Costing, Files and Money. The Money
  tab has the invoices and, for the owner, the job's figures and profit on each bill. Printing, letters, a repaint,
  all the figures and deleting the job are under More. Photos and documents show only under Files
- Six people at once: line edits carry a version and lock the estimate, so a change made by someone else is never
  overwritten; each garage database has its own connection limit (20) and PostgreSQL allows 200
- Removed: the per panel type painting rates on the Staff page. They are still in the database but no longer used
- Upgrading: sections where the workshop manager set an amount before 1.5.0 keep it until the costing sheet has lines
  for that section. Labour typed before 1.5.0 has no bill; the form puts it on the job's first bill when it is next saved
- Database: migration BillsPaintAndSalvage

## 1.4.0, one job screen and the garage's second list

- One job screen. Claims (every estimate and supplementary, the DR supplementary included), DR, Parts, Work order,
  Costing, Photos and Invoices all open as tabs inside the job page; nothing jumps to another page. Old links to
  an estimate, the parts page, the work order or costing land on the right tab. The tab and estimate are in the
  address, so Back and a reload keep the place
- The job's steps are a slim line under the title; clicking a step opens its tab. The job value and work done sit at
  its right end. The activity panel is gone from the job page
- Settings has the owner's activity log: everything done in the garage, newest first, filtered by job number and dates
- New job: typing part of the vehicle number drops down the saved vehicles with their owner and number of jobs.
  Picking one fills the vehicle and asks whether the owner is the same
- Estimate lines: a paint line is just section, panel, Paint or Touch up and amount, in one row. Only spare parts show
  the basis box
- Use same (US) is back in the assessor's codes
- A group amount shows once, in a cell merged across its lines, in saved revisions as well as the open one
- Spare parts get no price box at the assessor's visit: he marks them, the garage sends the parts quotation, and his
  allowed price comes back through the quotation step with his signed sheet
- Per garage settings: Technicians sign in (off at this garage: technicians get no login, any signed in technician is
  signed out, and the workshop manager keeps the work order) and Finish photos before the invoice (on at this garage:
  no invoice until the photos of the finished vehicle are uploaded as Finish photos)
- Costing: when the work order names no painter, the accountant picks him on the costing sheet, and he is put on the
  work order's painting section. Once named, he is changed on the work order
- New document type Finish photos
- Fix: date filters on the owner's log are sent to the database in UTC
- Database: migration GarageSettings

## 1.3.0, DR supplementary and the dealer's parts quotation

- Spare parts the assessor marks DR or TR go to a DR supplementary when his revision is saved. There is one per claim,
  made the first time it is needed; DR parts from later visits join it. The line stays on its own estimate as history,
  shown as moved, and no longer counts in that estimate's total. Later revisions there can't change it
- The assessor decides DR parts on the DR supplementary after dismantling, in its own revisions with the signed sheet
  (use same, RC, allowed, not approved and so on). From there they follow the same path as any part: quotation, his
  price, buying. Lines can't be added to the DR supplementary by hand, and its parts can't be removed
- DR parts are on the work order to be taken off, highlighted, until the assessor decides them
- No invoice of any kind can be made while a DR part is undecided, not even by the owner. The Invoices tab says why.
  A part he does not approve is simply not charged
- New DR tab on the job card: every DR and TR part with where it was marked, the date, the assessor's decision, the
  allowed price and whether it is bought and received
- Repair and labour lines marked DR or TR stay on their estimate as before; only spare parts move
- Parts quotations print in the parts dealer's name (Auto Zone Lanka), laid out like the dealer's own book: date,
  vehicle no, model, claim no, quotation number, Qty, Description, Rate, Amount, total and signature. Nothing on it
  names the garage. The dealer's details and the next quotation number are set in Settings > Parts quotation, and the
  number runs across all jobs, continuing from the dealer's book. Quotations made before 1.3.0 have no dealer number
  and print with the job number instead
- Database: migration DrSupplementary. The guard on assessed estimate lines now allows one change only: marking the
  line as moved to the DR supplementary

## 1.2.1, DR parts and the quotation step

- A part marked DR or TR no longer appears in the buying table or the shop prices. It is listed under Waiting for the
  assessor to check, and the server refuses a bill for it. Once the assessor allows it in a later revision it moves to
  buying, still marked DR, so it is shown apart on the final invoice
- DR and TR parts no longer count in the purchasing steps or in the Purchasing page's job list
- The Quotation to assessor step shows done only when a quotation was really sent. When the assessor gave every price
  at his visit it shows None made. When a quotation is out and more parts are waiting, it shows as under way
- The job card's Parts tab shows DR, waiting for the assessor
- Demo: job 6 has a door hinge marked DR

## 1.2.0, changes from the garage's first use

- Job numbers follow the garage's own book: prefix, kind of work and a running number, for example GAL/INS/1240 and
  GAL/PER/1241. Insurance, personal, mechanical and repaint jobs share one counter. Settings takes the prefix and the
  next number, and refuses a number already used
- New job starts from the vehicle number. If the vehicle is known, choose the same owner or someone else (sold car).
  Service advisor, assessor name and policy number are no longer asked when opening a job
- The service advisor is chosen on the estimate and printed on it
- Estimate: MR or RC can be set on any line, not only spare parts. Move to another section is offered only for spare
  parts. Totals for the open revision stay on screen while typing, with a total per section. A group amount is typed
  once in a merged cell across the grouped lines
- Assessor feedback codes are Approved, Not approved, DR and TR (test run report). DR can be set on any part
- Painting lines take a panel and Paint or Touch up, or Full paint. The car diagram is marked from them. A spoiler is
  added to every body type
- A work order section is made as soon as denting or painting lines are entered. Booth line up is removed
- A revision can't be locked until the signed amendment sheet for it is attached. The assessor's allowed parts prices
  also need the signed sheet
- DR and TR lines are highlighted on the work order (with a DR column on the parts list) and printed apart on the final
  invoice, after the normal lines
- Purchasing: purchase orders with a tick per part, numbered GAL/PO/n, printable and cancellable. Bills show the job
  number and vehicle number. Shops open to show their own bills. The shop price panel and the shop the assessor named are
  shown again on the parts table (see bug below)
- Shortcut bar on every job page back to the job, estimate, work order, parts, costing, files and invoices
- Job card shows its photos and documents on the Overview tab
- Job cards list and Home take a date filter: today, this week, this month or a date range
- Costing summary shows painting materials, painting labour and painting cost, then the same for denting, then parts
  and other costs
- Work order: the workshop manager types each technician's labour amount. Percentages are still accepted if no amount
  is typed
- Petty cash: a fixed float in Settings, top up and return buttons, expenses paid from petty cash, and a daily balance
- Delete job: owner or admin only, with a reason. Refused while the job has invoices, receipts, bills, repaints or any
  money not reversed. The job is hidden, not erased, and the delete is in the audit log
- New Admin role with every right, the same as the owner
- Bug: after the assessor changed a part's allowed price the shop price panel was hidden and the shop field could not
  be edited. Both are back. No error was found in the server side; a test now covers this case
- Database: one migration (GarageVisit) for the above

## 1.1.1, parts quotation in the assessor's order

- Spare parts now follow the way the assessor works. At his first visit he marks the parts to be bought, with no price.
  The garage sends its quotation for those parts. The assessor checks the prices with shops he knows, allows a price for
  each part and names the shop and its phone number. The garage then buys at that price or below
- Purchasing: a Quotation to the assessor panel lists the parts he marked, starting each price on the highest shop price
  typed in, with that shop as the reference. Save and print quotation keeps it, numbered 1, 2, 3 on the job, and it can
  be printed again
- Purchasing: a Prices the assessor allowed panel takes the allowed price, shop and phone for each quoted part. Saving
  adds a locked assessor revision to the estimate, so approved amounts still come from one place. A part can be left
  for later, and a wrong price is corrected by entering it again as another revision
- The parts table and the job's Parts tab show where each part is (not assessed, to quote, with the assessor, allowed,
  bought) and the shop the assessor named
- Purchasing steps are now: Assessor marks parts, Quotation to assessor, Assessor allows prices, Buy below price,
  Stores GRN, Allocate
- Estimate entry: the list of earlier lines now floats over the page next to the description box. It opens below the
  box, or above it near the bottom of the screen, and grows to fit its lines, so nothing has to be scrolled to see it
- Logos: Settings takes a second logo, the white lettering version for the dark menu and the dark side of the sign in
  page. Without it the normal logo shows on a white card. The demo uses Green Auto Lanka's logo from their own file.
  The Velkora Systems logo is used on the sign in page and at the foot of the menu
- Database: one migration adds the parts quotations, the shop the assessor named on each decision, and the menu logo

## 1.1.0, workflow update from Green Auto Lanka's notes

- Opening a job is one page. Find the customer by name, phone or vehicle number and pick his vehicle, add another vehicle
  for him, or register a new customer as before. Then tick the kinds of work: insurance claim, personal body and paint,
  mechanical, any mix. Several claim forms can be added while opening the job, each with its own insurer and claim number
- Check-in comes right after: print the inventory sheet, choose the service advisor, attach the signed sheet from a file
  or take it with the webcam. Skip for now opens the job card with an "incomplete check-in" note and a way back
- Take photo: any document can be captured from a webcam (the stand camera), with retake and "save and take another".
  The chosen camera is remembered on that computer
- A document can be replaced. The old copy is kept, marked replaced, and shown under its history. Opening a document is
  recorded in the activity log
- The job card is split into tabs: Overview, Check-in, Claims and estimates, Parts, Work order, Costing, Documents,
  Invoices and payments. The step bar is shorter (Check-in, Estimate and assessor, Parts when there are parts, Workshop,
  Invoice, Paid) and each step opens its tab. A missing check-in no longer holds the job up
- QC is no longer a step. A work order section goes Not started, In progress, Done, and the job is ready to bill when
  every section is done. Sections marked "QC passed" before the update count as done. The printed work order keeps its
  paper QC column
- Signed assessor sheet: each locked assessor visit has its own place to attach the signed amended sheet
- The work order fills itself: sections are added from the estimate once the assessor's visit is locked, straight away for
  work the customer pays for, and when work before approval is allowed. Sections are never removed automatically.
  Work started before approval prints "APPROVAL NOT GRANTED" on the work order
- Expenses have Paid to and Reference fields, and two new categories, Outside services and Commission. Commission is a job
  cost only: it is never put on the customer's bill
- Finance: open any job to see approved against actual cost by section (denting and painting labour, insurance and
  personal kept apart, mechanical, parts, consumables), what was billed and collected by method, job expenses and profit
- Finance: JOB DETAILS Excel export in the garage's own column layout, with the repaint jobs and expenses sheets. Two
  columns, approved mechanical and mechanical labour cost, are added after REMARK so the garage's columns stay in place
- A customer bill that carries amounts the assessor did not approve says how much is above the approved amount. The
  internal costs never print
- Workshop board: filters by kind of work, technician, service advisor and past promised date; even columns, empty
  columns kept narrow; cards show the kinds of work, progress and the due date
- Salvage report groups the returned parts by claim and shows the quantity and the date the work was finished
- Fixed: invoices did not send the discount and gross figures to the screen (from 1.0.0)
- Fixed: the job finance view showed 0 approved for a personal job before any invoice; work the customer pays for is
  approved at the estimate, the same way it is billed
- Database: one migration adds the job categories, expense paid to and reference, and the document revision and replace
  links. Existing jobs get their categories from their type, their customer's own work and their extra claims

## 1.0.1

- Fixed: the Customers page showed "Something went wrong" instead of the list. The database could not sort the list
  the way it was written; it now sorts on the plain columns. A test now opens the list and searches it by name, phone
  and vehicle number

## 1.0.0, restructured after the garages' daily use

- Letterhead: Settings takes three pictures, the logo, the top of the letterhead and the bottom of it. Estimates,
  invoices, letters and other printouts print on the garage's own letterhead when it is set
- Vehicle inventory sheet: the garage's own paper sheet, printed from the job with the customer, vehicle and job
  filled in. Staff tick it by hand, get the customer and the service advisor to sign, and upload the signed copy to
  the job as "Vehicle inventory sheet". The job card shows an Inventory sheet step until the copy is uploaded. The
  on screen check-in list in the new job steps is gone
- Customers: a Customers page with every customer, their vehicles, jobs and bills. A regular customer can be picked
  when opening a job for another vehicle, and a customer typed in again with the same name and phone keeps one record
- Several claims on one job: Add estimate, New insurance claim, for another claim form on the same vehicle, with its
  own insurer, claim number, assessor visits and supplementaries. Each claim gets its own insurer invoice; the
  customer gets one bill per job for everything that is theirs. Letters, estimates and assessor sheets use the claim's
  insurer and number. The Assessor and Invoice steps on the job card count every claim
- Estimate lines: typing two letters of a description offers lines used before, with the last amount
- Parts quotation for the assessor: printed on the letterhead from Purchasing, with the garage's price for each part
  and the shop it was checked with as the reference
- Stores: the rate (average cost) of an item can be changed with a reason. The stock value moves by the difference
- Costing sheet: entered by the store keeper after the job, checked and locked by someone else
- Expenses: an expense can be for a job. Choose the job, then whether the customer is charged (price on the bill,
  starts at the cost and can be changed), it is a free service (on the bill at the normal price, then taken off as a
  discount), or it is only a job cost
- Finance replaces Reports: income statement (revenue, deductions and discounts, cost of jobs, gross profit, operating
  expenses including other staff salaries, net profit), cash flow, balance sheet, profit by job and six months, for
  any period. Technicians' job pay is a cost of the jobs; other salaries are an operating expense
- Quick access: a row of shortcuts on the home page and a shortcut menu in the top bar
- Fixed: a regular customer whose phone was stored with spaces was not matched when typed again

## 0.9.1

- Job card: the Parts step now follows purchasing and stores. It is done when every spare part still allowed on the
  estimates is allocated to the job, and shows "2 of 3 allocated" on the way. It no longer waits for the spare parts
  section of the work order
- Billing waits for the work: an insurer invoice or customer bill can be made once every work order section has passed
  QC. Only the owner can bill earlier, and must give a reason that stays on the invoice

## 0.9.0, fixes and additions after the garage's walkthrough

- Purchasing: the Stores GRN and Allocate steps now follow what stores actually did. Each part shows whether it is waiting
  for GRN, at stores or allocated to the job, and the purchasing list says the same for each job
- Prices from shops: the shop picker reads "Add a shop you asked" and has "New shop..." to add a shop there and then.
  Choosing where a part was bought fills in that shop's price
- Printed costing sheet: quantity column only. Rates stay with stores and the amounts are worked out when the sheet is typed in
- Opening stock: a new Stores screen to enter what is on the shelves with the cost of each unit, once per item and before
  the item is used. A stock adjustment that finds more stock now takes the cost of what was found
- Assessor pen colour removed from the revision screens
- "Working before approval" clears itself once the assessor has decided every line of the main estimate
- A job with no spare parts on its estimates goes on without a spare parts section, so it never waits for parts.
  Miscellaneous work no longer shows as "Parts" on the boards
- Amended estimate printout: each line with the assessor's decision, the allowed amount and the customer's share,
  group amounts, section totals and the totals for the insurer and the customer
- Letters to insurers, filled in from the job card: claim release, claim and towing release, towing charges release,
  advance payment from the customer, advance payment from the garage and delivery order request (tick the parts).
  The customer's letters carry no garage letterhead; the garage's letters do. Printing one is noted on the job's activity
- Settings: the garage's bank account and who signs the garage's letters. Insurers have a postal address; the known
  insurers get theirs filled in automatically
- Customer's own work: on an insurance job, Add estimate, Customer's own work, for repairs outside the claim that the
  customer pays himself (for example the back of the car when the claim covers the front). It skips the assessor,
  goes on the work order straight away and is billed in full on the customer bill, never on the insurer invoice
- Job card: Supplementary and Customer's own work are under one Add estimate button

## 0.8.0, the garage's own paper forms

Changes agreed with the garage after the demo.

- Costing sheet works like the garage's paper sheet. It is printed blank with the work order, filled by hand in the
  workshop and signed by the store keeper and the workshop manager. The front desk then types in only the quantities.
  Rates come from the stores average cost and, for paint, from the paint formula of the colour code written on the sheet,
  so every amount works itself out
- The sheet has every row of the paper: paint section (cataloy, sanding papers by grit, sanding discs, filler, thinners,
  masking, papers, filter, tack cloth, plastic primer, paint under code, main, pearl and under body coating with the colour
  code, lacquers, cotton waste), denting section, insurance other consumable cost (50%) and mechanical labour. Wheel
  alignment and AC re-gas are charges: amount, shop, bill number, cash or credit
- Lines written below the printed rows can be added, each tied to a stores item
- Labour: the workshop manager writes the denting and tinkering and the mechanical charges on the sheet; they become the
  section's job amount. Painting labour comes from the painted panels on the car diagram and the rate of each panel
- Anything stores already issued or mixed for the job counts towards the sheet, so nothing is counted twice. The sheet
  can't show less than was issued. Paint mixed in a colour that no paint row names is shown until it is written on a row
- Check and lock: someone other than the person who typed it in checks it against the paper and locks it (store keeper,
  workshop manager or owner). Locking takes the extra materials out of stock, makes the shop bills for charges, allocates
  the received parts and writes each worker's pay as owed
- The printed costing sheet follows the paper layout, blank or filled in, with signature lines for the store keeper and
  the workshop manager
- Stores: Costing sheet rows. The store keeper links each printed row to its stores item, adds, reorders or switches off
  rows, and can make stores items for rows that have none
- Painter rate per panel: a full paint rate and a touch-up rate for each panel (left and right share one rate), set by the
  workshop manager on Staff and payroll, Worker pay. Replaces the rate per body type
- Touch-ups: a new panel mark for painting part of a panel. Shown in pink on the car diagram; the other marks now use
  brighter colours so they are easy to tell apart
- Work order printout laid out like the garage's form: denting and painting side by side with QC boxes, DR, jig mounting,
  dentor and dentor amount, booth line up, painter, painted panels, the car diagrams, comments and signature lines for the
  store keeper and the workshop manager. Jig mounting and booth line up are set on the work order
- DR: lines the assessor marked DR (dismantle report) are listed on the work order section they belong to
- Repaint jobs: opened from the job card of the job being redone. A repaint has its own work order and costing sheet, is
  never billed, and its cost shows as a loss in the profit report
- New position: service advisor. Opens and edits jobs and estimates and sees the live board
- Invoice laid out like the garage's: customer, vehicle and invoice details boxes with contact number, address, pay
  status and time, numbered lines, a total for each section and lines for the authorised signatory and date
- Salvage report printout: the replaced spare parts of the job, with Received by and Date. From the Parts tab of the job card
- Demo data updated for all of the above, with a service advisor login

## 0.7.3

- New command `tenant-list`: shows every garage, the address to open it and the owner's login
- Command mistakes, such as adding a garage that already exists, now show a plain message instead of an error dump

## 0.7.2

- Demo data: `tools/demo-data.mjs` loads ten made-up jobs at different stages, with staff, logins, shops, stock, paint, invoices, cheques and expenses, through the normal API. It refuses to run on a garage that already has jobs
- Sign in page laid out as in the proposal: the garage logo, a line under it and what the garage does on the left, the form on the right. The two lines are set in Settings, under Sign in page
- "Keep me signed in on this device". Without it the sign in ends when the browser is closed
- Sign out goes to the sign in page. Pressing Back afterwards no longer shows the previous screens
- The sign in page has its own address, /sign-in. After signing in you go back to the page you asked for
- Printouts (estimate, assessor sheet, work order, inventory) open in the same tab, with Back to return
- Attached photos and PDFs open in a viewer inside the job card instead of a new tab, with a Download button
- Expenses: shop bills are paid from the Bill tab right there, instead of jumping to Purchasing
- Expenses list shows the date of each payment, not the time it was typed in, and fits without cutting off the amount
- Fixed: creating a job with a time in Sri Lanka time (+05:30) caused a server error. Times are now converted to UTC before saving

## 0.7.1

- Staff and payroll opens on Worker pay, laid out like the payroll screen in the proposal: earned this month from the costing sheets, job pay and salaries paid from Expenses, balance still owed, pay type per worker (per panel, jobs allowed by the workshop manager, monthly), paid by week, painter rate per panel. Export to CSV
- Worker pay can be seen by the owner, accounts and the workshop manager. Technicians, stores and purchasing can't open it
- Attendance, overtime, weekly advances and payroll approval stay in Phase 2. The page says so instead of showing empty figures
- Invoice page: the printed invoice no longer gets cut short when there are payments listed under it

## 0.7.0, milestone 6 (invoices, receipts, expenses and reports)

- Insurer invoice and customer bill made from the approved revisions, one invoice across the main estimate and the supplementaries, each line tagged with where it came from
- Lines still with the assessor stop the invoice. Only the owner can go ahead, with a reason that is printed on the office copy
- Invoice page laid out as the printed document, with a Record a payment panel: cash, cheque, bank or card. A payment short of the balance can be recorded as an insurer deduction with a reason
- Cheques stay in hand until deposited (not before the date on the cheque). A returned cheque puts the amount back as owed
- Advances from customers on personal and mechanical jobs, set against the customer bill when it is made
- Credit notes, owner only. The invoice itself is never changed
- Expenses and worker payments: daily expenses by category, worker pay limited to what he has earned, salaries. Export to CSV
- Outstanding: owed to us by age, and what the business owes by due date. Export to CSV
- Cash flow: money in and out by day, opening and closing balance, where the money is, cheques to deposit. Export to CSV
- Move money: owner's money in or out (also used for opening balances), cash banked and cash drawn. Cash in hand and the bank can't be taken below zero by a move
- Profit for a month, owner only: profit and loss, last six months, gross profit by job type, margin by insurer. Export to CSV
- Home shows collected today, due from insurers and invoiced this month for those who can see money
- Job card: Costing and Payments tabs. The dark action becomes Create invoice once QC is passed
- Invoices and amounts owed can only be opened by front desk, accounts and the owner. Technicians, stores and purchasing do not see them
- Activity list describes money, stores and purchasing actions in plain words, without amounts

## 0.6.0, milestone 5 (stores, paint and costing)

- Stores items with categories, units and reorder levels; stock levels with OK, getting low and reorder
- Every stock change is a movement (opening, received, issue, return, adjustment, paint mix) at moving average cost. Stock can't go below zero and movements can't be edited
- Goods received from a shop on cash or credit, through the same once-per-shop bill guard
- Material requests from the workshop or the technician's phone. Extra requests need the workshop manager's approval before the stores issue them
- Stock adjustment after a count, with a reason, shown in the accounts
- Spare parts bought for a job: received by the stores, then allocated to the job
- Paint mixing: machines with a charge per gram, base paints with prices and stock, formulas imported from Excel (template provided), mix cost per base, machine charge and total, base paint taken from stock, refill forecast from the last 30 days
- Costing sheet per job: paint section, denting section, other consumables, mechanical and outside work, with the job cost so far
- The workshop manager hands the sheet to stores once every section is done; the store keeper adds anything missing and allocates it. Allocation moves received parts to the job and writes each worker's share of the job and panel pay as owed to him

## 0.5.0, milestone 4 (purchasing)

- Shops with phone and credit days
- Prices from shops for each part, best price marked, and the quotation total for the insurer
- Approved price, the shop the assessor checked, target buying price (target margin in Settings, 20% to start), shop, bill number, cash or credit, our cost and margin for every part
- A bill number can be entered only once for each shop. Entering it on another job is stopped and shows the job it is on
- Buying above the approved price needs the owner
- Bills on credit with due dates, shop balances, and paying a bill only up to what is owed. A second click on Pay is refused
- Cash bills are paid when entered
- Owner can cancel a bill entered by mistake while nothing is paid on it. It stays on record and its entries are reversed
- Double entry ledger with the chart of accounts. Every bill and payment posts a balanced entry; the database refuses changes to entries and entries that don't balance

## 0.4.0, screens matched to the proposal

- Full side menu with Work, Parts and stores, Money, People and Manage groups and counts. Parts not built yet are marked Soon
- Garage logo shown straight on the dark menu
- Breadcrumbs with a back arrow on every page
- Bell with the "Needs your attention" list, Ctrl K jumps to search, sign out moved to the user menu
- Home: open jobs, jobs with the assessor, work before approval, average time in the workshop, "Where the vehicles are" and "Needs your attention"
- Job card: stage tracker from vehicle in to paid, tabs for details, estimate, parts, work order and documents, job value, work done and activity
- Estimate tab shows each line's action, approved amount and difference, with moved lines under their new section
- New job in four steps: vehicle and customer, job type and insurer, check-in photos, inspection list. Adds assessor, service advisor and promised delivery
- Work order as section cards with a tick list built from the approved estimate and the car diagram, progress, team and labour
- Workshop board with every open job by stage, filtered by job type and worker
- Live board: who is working on what, what was done today, and sections finished this week by technician
- Estimates list with what each one is waiting for
- Phone view for technicians: their own jobs, tick list, photos and "mark done". A technician login is linked to a staff member
- Staff list moved to Staff and payroll

## 0.3.0, milestone 3

- Documents on every job: claim form, vehicle inventory sheet, signed assessor sheet, photos, supplier bills and others
- Checklist of required documents by job type; closing a job with a required document missing is owner only and recorded
- Files checked by content (PDF, JPEG, PNG, WEBP), up to 15 MB, photos made smaller in the browser before upload
- Removing a document is owner only and needs a reason; the file stays until the clean up
- Vehicle check-in sheet with items, fuel level, mileage and remarks, printed for the customer to sign
- Office PC copy: device keys in Settings and the Workshop Desk Backup program, which copies each file into a folder per job and checks it
- Home shows a warning when the office PC has not copied for more than 3 days

## 0.2.0, milestone 2

- Back button at the top left of every page
- Workshop staff list (name, trade, phone) in Settings
- Work orders: sections DT, PT, SP, MC, MS with sub numbers, people and shares, status through QC, notes
- Job amounts set by the workshop manager and shared by percentage; painting amount from painted panels times the panel rate
- Panel rates per body type in Settings
- Job moves to "In workshop" when work starts and to "Completed" when every section passes QC
- Garage logo upload (PNG or JPEG, checked by file content), shown on the menu and printouts
- Printouts: estimate, assessor sheet with blank allowed and remarks columns, work order with the car diagram

## 0.1.2 (22 Nov 2026)

- Restored Properties/launchSettings.json so "dotnet run" starts in Development and reads user secrets, on port 5080

## 0.1.1 (22 Nov 2026)

- Database connection for development moved to user secrets; no password in the repository
- Clear message at start up when PostgreSQL refuses the user name or password

## 0.1.0, milestone 1 (22 Nov 2026)

First working build of Phase 1.

- Garages in separate databases, chosen by host name; command to create a garage
- Sign in, sessions, lockout, positions and permissions, staff logins, audit log
- Job cards with accident date, insurer, claim and policy numbers, vehicle lookup by plate
- Estimates by section, assessor revisions with codes, groups, ref lines, moves and deletions, locked revisions
- Supplementaries, work allowed before approval
- Car diagram for seven body types with clickable panels
- Settings: garage details, OA default share, insurers, staff logins

Not in this version: documents and photos, purchasing, stores, paint mixing, costing sheets, invoices,
accounts, payroll, SMS. See TECHNICAL_DEBT.md.
