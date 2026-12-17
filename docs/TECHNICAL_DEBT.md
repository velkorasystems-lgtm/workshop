# Open items

| Issue | Impact | Priority |
|---|---|---|
| One PostgreSQL login for all garage databases | Weaker isolation if a bug picks the wrong database | High, before go-live |
| No backups yet | Data loss on server failure | High, before go-live |
| Owner two-step sign in not built | Owner account depends on one password | High, Phase 1 |
| Parts the assessor marked to buy count as pending until his prices are entered | The job's approved total is lower until then | By design |
| Unapproved spend on work before approval not calculated | The flag and pending lines show, the rupee figure does not | Comes with purchasing and costing |
| Files kept on the server disk | Lost with the server unless the office PC has copied them | High, move to Cloudflare R2 before go-live |
| The 6 month removal of copied files is not running yet | Server disk keeps growing | Medium, milestone 7 |
| Workshop board cards can't be dragged between stages | Stage is worked out from the estimate and work order, so the card is opened to update it | Low, decide with the garages whether dragging is needed |
| Formula import uses our template | The garages' own formula Excel files may be laid out differently | Medium, adjust the reader when their files arrive |
| Paint mix cost on the costing sheet uses the base price list, the accounts use the stock average cost | The two can differ by the gap between the price list and what was paid | Low, by design: the garage prices paint from its list. Revisit if the owner wants one figure |
| No "standard quantity" per item yet | Every request is marked standard or extra by the person asking | Medium, add standard quantities per item once the garages give them |
| Parts cost reaches the profit report when the part is allocated to the job, not when the job is invoiced | A job invoiced this month with parts allocated next month shows a high margin now and a lower one later | Medium, decide with the owner whether profit should follow the invoice date |
| Expenses are not stopped when cash in hand would go below zero | A missing opening balance shows as negative cash. The cash flow page asks for the opening balance | Medium, decide with the owner whether to block |
| Payment slip for signature (shown in the proposal) not built | Worker payments are recorded but no slip is printed | Low |
| Outstanding has no Send reminders button yet | Comes with the SMS connector | Milestone 7 |
| Demo data shows every status change and invoice at the time the script ran | Looks like all work happened today in the activity list and the "in section" column | Low |
| Jig mounting is kept as Yes/No | Its exact use at the garage is not confirmed | Low |
| Commission is agreed per job as an amount; no rates per agent | Staff type each commission | Later, if the garage wants rates per agent |
| General discounts are not built; agreed that only the owner may give them. Only free services come off the bill as a discount | Nothing to enforce yet | Medium, when discounts are added |
| Allowed amount below the approved estimate (kept as profit) is not reported on its own | It shows only inside the job profit | Low |
| Customer's own work added after the customer bill is made can't be billed | The customer bill is made once per job | Medium, add a second customer bill or a credit note flow when the garage needs it |
| Letters are printed from the browser, not kept as files | The activity list shows a letter was printed, not the letter itself | Low |
| Letter wording is our rewrite of the garage's own letters | The garage may want its exact wording | Low, adjust after the garage reads them |
| Insurer addresses filled in automatically come from the garage's letters | An insurer that moves needs its address changed in Settings | Low |
| A job charge or free service can't be added after the customer bill is made; only "job cost only" can | A late charge has to be collected outside the bill | Medium, same fix as customer's own work after the bill |
| Customer details are edited without a version check | Two people editing one customer at once: the last save wins. Changes are in the audit log | Low |
| Stock rate change is allowed for anyone with stores rights | A store keeper can change cost rates, which moves profit. Every change is audited with a reason | Medium, confirm with the owner whether only the owner should do it |
| Paint Corner's logo and letterhead files are not in yet | Their printouts use the plain header until they are uploaded in Settings | Before Paint Corner goes live |
| Profit by job lists jobs billed or paid for labour in the period | A job with costs this month and its invoice next month shows next month | Low, by design on the accrual basis |
| Webcam capture has no crop or rotate | A scanned sheet keeps the edges the camera sees | Low, add crop if the garage asks |
| The JOB DETAILS profit column is our figure: income less labour, materials, parts and job expenses | It may differ from the profit the garage worked out by hand in its own sheet | Medium, compare one month with the owner |
| The JOB DETAILS headers are spelled correctly (Commission, Customer, Total, Deposit, Consumable) | The garage's old sheet has them spelled differently, so a formula looking up a header by name would not find it | Low, confirm with the garage |
| The check-in sheet is only a warning, never a block | A job can be finished and billed without the signed sheet | Low, by the client's request; the job card keeps the warning |
| Kinds of work can't drop insurance once a claim exists, and insurance can't be added from Edit job | Use New insurance claim to add one | By design |
| The assessor's prices are saved and locked as a new revision straight away | A typing mistake needs another revision to correct it | Low, every revision is kept and audited |
| Purchase order lines are always quantity 1 | A part needed twice goes on two lines | Low, add quantity when the garage asks |
| The assessor's allowed prices are entered for one estimate at a time | A job with two claims needs two entries, each with its own signed sheet | Low |
| A deleted job stays in the database, hidden | Its number is not reused; an owner can't undo the delete from the screen | Low, add a restore page if needed |
| Technician labour can be amounts or percentages | If amounts don't add up to the section amount, costing falls back to shares | Low, by design |
| Job number prefix and next number must be set by the garage before go-live | Without them the prefix is the garage name's initials and numbering starts at 1 | Before go-live |
| The dealer's logo is not printed on the parts quotation, only his name in large type | The quotation looks less like the dealer's book | Low, add a logo upload when the garage sends a clean logo file |
| Repair and labour lines marked TR stay on their estimate and the owner can still invoice past them with a reason | Only spare parts get the hard invoice block | Low, by the garage's choice in 1.3.0 |
| "Work before approval" is cleared only when the main estimate has no pending lines; DR parts moved in the same save are counted as pending for that one check | The flag stays on until the next locked revision | Low |
| The server still accepts a price on a spare part in an assessor revision; only the screen hides the box | A price could be sent by a script or an old browser tab | Low, the quotation step is the only screen path |
| The costing sheet keeps its own step line under the job's step line | Two step lines on the Costing tab | Low, cosmetic |
| Per panel type painting rates are kept in the database but unused since 1.5.0 | None; pay uses the rate per panel | Low, remove the table in a later release |
| A part's price box is hidden at the assessor's visit only in the screen; the server still accepts a price | A price could be sent by hand through the API | Medium |
| Profit per bill shares materials and expenses by panels painted | A bill with mostly denting carries less of the shared cost than it used | Low, by the garage's choice. Revisit if they want another key |
| Profit per bill uses the approved amount, not what was invoiced and collected | Deductions and discounts show only in the job total | Low |
| Lines added to the estimate after the work order was printed are not listed on a change slip | The workshop sees them on the screen and on a reprint | Medium |
| Salvage is not linked to the estimate line from the screen | The part is described in words; the server accepts the line for later use | Low |
| claude-security scan not run on 1.7.0 (an independent code review was done and its findings fixed) | Findings of a full scan, if any, are unknown | High, before go-live |
| File tiles load the full photo, not a small copy | Slow on a weak connection when a job has many large photos | Medium, make small copies on upload |
| A login the owner gives a new password is not made to change it at the next sign in | The person keeps the owner's password until he changes it himself | Medium, add a forced change if the owner wants it |
| Outside charges on the costing sheet are not billed on a personal job | They are charged as a job expense instead | Low, by design |
| Materials replace the estimate's miscellaneous only on jobs with no claim at all | A job with both a claim and the customer's own work bills its customer part from the estimate | Low, confirm with the garage |
| The outstanding report lists invoices; approved work not yet invoiced is on the Invoices page | A job waiting for its claim form shows only once invoiced | Medium, add a "not invoiced yet" part if the owner asks |
| Older repaints keep their RPT numbers | Only repaints opened from 1.7.0 are numbered after the first job | Low |
