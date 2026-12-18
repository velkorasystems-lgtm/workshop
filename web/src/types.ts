export type JobType = "Insurance" | "Personal" | "Mechanical" | "Repaint";
export type JobStatus = "Open" | "InWorkshop" | "Completed" | "Closed" | "Cancelled";
export type Section = "Parts" | "Misc" | "RemoveRefit" | "Repair" | "Paint" | "Mechanical";
export type PartBasis = "None" | "RC" | "SH" | "AP" | "MR";
export type AssessorCode = "Allowed" | "DismantleReport" | "UseSame" | "NotNecessary" | "OwnersAccount" | "Deleted" | "Grouped" | "Ref" | "NotApproved" | "TestRun";
export type BodyType = "Sedan" | "Hatchback" | "Wagon" | "Suv" | "Kei" | "Van" | "DoubleCab";
export type PanelWork = "Replace" | "ReplacePaint" | "DentPaint" | "Paint" | "RemoveRefit" | "TouchUp";
export type Role = "Owner" | "WorkshopManager" | "FrontDesk" | "Purchasing" | "StoreKeeper" | "Accounts" | "Technician" | "ServiceAdvisor" | "Admin";
export type LineState = "NotAssessed" | "Approved" | "Pending" | "NotAllowed" | "InGroup" | "MovedToDr";

export interface Me { id: number; displayName: string; role: Role; permissions: string[]; garageName: string }

export interface JobListItem {
  /** Repaint sub jobs opened from this job. */
  repaints?: number;
  id: number; jobNo: string; jobType: JobType; status: JobStatus; province: string; plateNo: string; vehicle: string;
  customer: string; insurer: string | null; vehicleInAt: string; accidentDate: string | null; workAllowedBeforeApproval: boolean;
}
export interface Page<T> { items: T[]; total: number; pageNo: number; pageSize: number }

export type EstimateCard = {
  id: number; label: string; estimateNo: string; latestRevision: number | null; hasOpenRevision: boolean; lineCount: number;
  estimateTotal: number; insurerTotal: number; customerTotal: number; pendingLines: number; paidByCustomer: boolean; isDr: boolean;
} & ClaimFields;
/** A further insurance claim has its own insurer and claim number; a supplementary points to the claim it belongs to. */
export interface ClaimFields { isClaim: boolean; claimEstimateId: number | null; insurerId: number | null; claimNo: string; policyNo: string; accidentDate: string | null }
export type JobCategory = "Insurance" | "Personal" | "Mechanical";
export interface Job {
  id: number; version: number; jobNo: string; jobType: JobType; status: JobStatus; bodyType: BodyType;
  customer: { id: number; name: string; phone: string; address: string };
  vehicle: { id: number; province: string; plateNo: string; make: string; model: string; bodyType: BodyType };
  insurer: { id: number; name: string; address: string } | null;
  claimNo: string; policyNo: string; accidentDate: string | null; vehicleInAt: string; mileageIn: number | null; notes: string;
  workAllowedBeforeApproval: boolean; workAllowedBy: string; workAllowedHow: string; workAllowedAt: string | null;
  workRequestedAt: string | null; workRequestedBy: string | null;
  estimates: EstimateCard[];
  totals: { estimateTotal: number; insurerTotal: number; customerTotal: number; pendingLines: number };
  panels: { panelId: string; work: PanelWork }[];
  paintedPanels: number; createdAt: string;
  promisedOn: string | null; advisorId: number | null; advisorName: string | null; assessorName: string;
  steps: { name: string; state: "done" | "current" | "todo" | "skipped"; label: string | null }[];
  workDone: number; stage: Stage; documents: number; partLines: number; sections: number;
  repaintOf: { id: number; jobNo: string } | null; repaints: { id: number; jobNo: string; notes: string; status: JobStatus; openedAt: string; panels: string[] }[]; touchUps: number;
  categories: JobCategory[]; inventorySheetAt: string | null;
  /** Who pays the customer bill when not the customer, and the agent who brought the job. */
  billTo: string; agentName: string; agentCommission: number | null;
}

export interface Line { id: number; lineNo: number; section: Section; description: string; basis: PartBasis; quantity: number; amount: number; locked: boolean; panelId: string; panelWork: PanelWork | null; report: string; movedToDr: boolean; sourceLineId: number | null; version: number }
export interface Decision {
  lineId: number; code: AssessorCode; basis: PartBasis; allowedAmount: number | null; movedToSection: Section | null;
  groupLabel: string | null; refLineNo: number | null; customerPercent: number | null; remark: string; garageBears?: boolean;
}
export interface Group { label: string; allowedAmount: number }
export interface Revision {
  id: number; version: number; revisionNo: number; visitDate: string; assessorName: string; pen: string; notes: string;
  isLocked: boolean; lockedAt: string | null; decisions: Decision[]; groups: Group[];
}
export interface LineOutcome {
  lineId: number; lineNo: number; section: Section; effectiveSection: Section; description: string; estimateAmount: number;
  state: LineState; code: AssessorCode | null; insurer: number; customer: number; group: string | null;
}
export interface Summary {
  revisionNo: number | null; estimateTotal: number; insurerTotal: number; customerTotal: number;
  insurerBySection: Record<Section, number>; pendingLines: number; lines: LineOutcome[];
  groups: { label: string; section: Section; amount: number; lineNos: number[] }[];
}
export type Estimate = {
  id: number; jobId: number; version: number; label: string; estimateNo: string; lines: Line[]; revisions: Revision[];
  openRevisionId: number | null; summary: Summary; defaultCustomerPercent: number; paidByCustomer: boolean; advisorId: number | null; isDr: boolean;
} & ClaimFields
export interface Insurer { id: number; name: string; isActive: boolean; address: string }
export interface Customer { id: number; name: string; phone: string; address: string }
/** A saved vehicle matching a part of its number, for the new job dropdown. */
export interface VehicleMatch { vehicleId: number; province: string; plateNo: string; make: string; model: string; customerId: number; customerName: string; customerPhone: string; jobs: number }
export interface VehicleLookup {
  vehicleId: number; province: string; plateNo: string; make: string; model: string; bodyType: BodyType;
  customerId: number; customerName: string; customerPhone: string; customerAddress: string; pastJobs: JobListItem[];
}
export interface UserRow { id: number; username: string; displayName: string; role: Role; isActive: boolean; employeeId: number | null; added: string[]; removed: string[]; effective: string[]; isSupport?: boolean }
export interface Person { id: number; name: string; role: Role }

export type Stage = "NoWorkOrder" | "WithAssessor" | "Parts" | "Denting" | "Painting" | "Mechanical" | "WaitingQc" | "Ready";
export interface PersonOnJob { employeeId: number; name: string; trade: Trade; sharePercent: number }
export interface BoardCard {
  jobId: number; jobNo: string; jobType: JobType; province: string; plateNo: string; vehicle: string; customer: string; insurer: string | null;
  stage: Stage; section: WorkSection | null; since: string; days: number; team: PersonOnJob[]; value: number; valueApproved: boolean;
  promisedOn: string | null; workBeforeApproval: boolean; progress: number;
  categories: string; advisorId: number | null; workers: number[] | null; overdue: boolean;
}
export interface AttentionItem { kind: string; title: string; detail: string; link: string | null; linkText: string | null }
export interface HomeView {
  openJobs: number; inWorkshop: number; ready: number; workBeforeApproval: number; avgDays: number | null; avgDaysBefore: number | null;
  finishedLast30: number; stages: Record<Stage, number>; vehicles: BoardCard[]; attention: AttentionItem[];
  personal: { dueMechanical: number; dueMechanicalJobs: number; duePaint: number; duePaintJobs: number; dueOnClaims: number; dueOnClaimsJobs: number;
    thisMonth: { type: string; jobs: number; profit: number | null }[] } | null;
}
export interface ActivityItem { id: number; at: string; userName: string | null; text: string; jobId: number | null; province: string | null; plateNo: string | null }
export interface LivePerson { kind: "user" | "staff"; id: number; name: string; role: string; doing: string; province: string | null; plateNo: string | null; dot: "working" | "waiting" | "late" | "idle"; doneToday: number }
export interface LiveView { people: LivePerson[]; justNow: ActivityItem[]; week: { employeeId: number; name: string; trade: Trade; sections: number }[] }
export interface WorkTask { key: string; text: string; done: boolean; doneAt: string | null; report: string; bill: string; waiting: boolean; lineNo: number | null; estimate: string }
export interface MyJob {
  sectionId: number; version: number; jobId: number; jobNo: string; province: string; plateNo: string; vehicle: string; section: WorkSection;
  subNo: string; status: SectionStatus; mySharePercent: number; others: PersonOnJob[]; tasks: WorkTask[]; progress: number; notes: string;
}
export interface EstimateRow {
  id: number; estimateNo: string; label: string; jobId: number; jobNo: string; province: string; plateNo: string; vehicle: string; insurer: string | null;
  state: "draft" | "entering" | "assessor" | "customer" | "pending" | "approved"; revisionNo: number | null; estimateTotal: number; approved: number;
  pendingLines: number; createdAt: string;
}
export interface Profile { name: string; address: string; phones: string; email: string; registrationNo: string; defaultCustomerPercent: number; targetMarginPercent: number; signInTagline: string; signInServices: string;
  bankAccountName: string; bankAccountNo: string; bankName: string; bankBranch: string; letterSignatory: string; letterSignatoryTitle: string;
  jobNoPrefix: string; nextJobNo: number; pettyCashFloat: number;
  quoteName: string; quoteAddress: string; quotePhone: string; quoteEmail: string; quoteRegNo: string; quoteFooter: string; nextQuoteNo: number;
  technicianLogins: boolean; finishPhotosBeforeInvoice: boolean; paintRatePerPanel: number }

export type Trade = "Tinker" | "Painter" | "Mechanic" | "Helper" | "Office" | "Manager";
export type WorkSection = "Denting" | "Painting" | "SpareParts" | "Mechanical" | "Misc";
export type SectionStatus = "NotStarted" | "InProgress" | "Done" | "QcPassed";
export type PayBasis = "PerJob" | "Monthly";
export interface Employee { id: number; name: string; trade: Trade; phone: string; isActive: boolean; payBasis: PayBasis }
export interface WorkSectionView {
  id: number; version: number; section: WorkSection; code: string; subNo: string; status: SectionStatus; notes: string;
  jobAmount: number | null; suggestedAmount: number | null; startedAt: string | null; doneAt: string | null; qcAt: string | null;
  assignments: { employeeId: number; name: string; trade: Trade; sharePercent: number; amount: number | null }[];
  tasks: WorkTask[]; progress: number; approvedValue: number;
  jigMounting: boolean | null; boothLineUp: string; drItems: string[]; labour: { bill: string; name: string; amount: number }[];
}
export interface PaintLineView { lineId: number; lineNo: number; estimate: string; description: string; bill: string; work: PanelWork | null; panels: number; panelsSet: boolean }
export interface PaintSheet { rate: number | null; rateSet: boolean; garageRate: number | null; lines: PaintLineView[]; bills: { bill: string; panels: number; amount: number | null }[]; panels: number; amount: number | null }
export interface WorkOrder {
  jobId: number; jobNo: string; jobVersion: number; bodyType: BodyType; paint: PaintSheet; bills: string[];
  province: string; plateNo: string; vehicle: string; customer: string; advisor: string; revisionNo: number | null; promisedOn: string | null; jobNotes: string;
  sections: WorkSectionView[];
  hasParts: boolean; notApproved: boolean; workAllowedBy: string; workAllowedHow: string;
}

export interface DocumentRow {
  id: number; documentTypeId: number; documentType: string; fileName: string; contentType: string; sizeBytes: number;
  note: string; uploadedBy: string; uploadedAt: string; pcCopiedAt: string | null; onServer: boolean;
  revisionId: number | null; replacesId: number | null; replacedAt: string | null;
}
export interface JobDocuments { documents: DocumentRow[]; checklist: { documentTypeId: number; name: string; required: boolean; count: number }[]; missingRequired: number }
export interface DocumentType { id: number; name: string; requiredInsurance: boolean; requiredPersonal: boolean; requiredMechanical: boolean; sortOrder: number; isActive: boolean }
export type InventoryState = "Present" | "Missing" | "NotApplicable";
export interface InventoryLine { itemName: string; state: InventoryState; quantity: number | null; note: string }
export interface Inventory { id: number; version: number; fuelLevel: string; mileage: number | null; remarks: string; checkedAt: string; lines: InventoryLine[] }
export interface BackupStatus { waiting: number; lastCopyAt: string | null; activeDevices: number }
export interface BackupDevice { id: number; name: string; createdAt: string; lastSeenAt: string | null; lastCopyAt: string | null; active: boolean }

export type PaymentTerms = "Cash" | "Credit";
export type PayMethod = "Cash" | "Bank" | "Cheque" | "SetOff" | "Card";
export interface SupplierRow { id: number; name: string; phone: string; address: string; creditDays: number; isActive: boolean; balance: number; isCustomerParts?: boolean }
export interface BillRow {
  id: number; version: number; supplierId: number; supplier: string; billNo: string; jobId: number; jobNo: string; plateNo: string;
  billDate: string; terms: PaymentTerms; dueDate: string | null; total: number; paid: number; balance: number; parts: number; cancelled: boolean; customerParts?: boolean;
}
export interface PartRow {
  lineId: number; estimate: string; lineNo: number; description: string; basis: PartBasis; state: LineState; code: AssessorCode | null;
  approved: number | null; quotes: Record<string, number>; priceCheckedFrom: string; target: number | null;
  bought: { billId: number; supplierId: number; supplier: string; billNo: string; terms: PaymentTerms; cost: number; billPaid: boolean; receivedAt: string | null; allocatedAt: string | null } | null;
  margin: number | null; marginPercent: number | null;
  stage: PartStage; quotedPrice: number | null; quotationNo: number | null; quotedOn: string | null; assessorShop: string; assessorShopPhone: string;
  orderNo: string; report: string;
  /** On the customer's own bill: no assessor, the garage sets the price. */
  customer: boolean; agreed: number | null; sellingPrice: number | null; customerOwn: boolean;
}
export interface OrderView {
  id: number; orderNo: string; supplierId: number; supplier: string; supplierPhone: string; date: string; notes: string; total: number; cancelled: boolean;
  lines: { lineId: number; description: string; quantity: number; price: number }[];
}
export type PartStage = "WaitingAssessor" | "ToQuote" | "WithAssessor" | "Open" | "Allowed" | "WaitingDr" | "Customer";
export interface QuotationView {
  id: number; no: number; quoteNo: number | null; sentOn: string; notes: string; total: number;
  lines: { lineId: number; estimate: string; lineNo: number; description: string; basis: PartBasis; price: number; referenceShop: string; quantity: number }[];
}
export interface JobPurchasing {
  jobId: number; jobNo: string; province: string; plateNo: string; vehicle: string; insurer: string | null; targetMarginPercent: number;
  quoteSuppliers: SupplierRow[]; parts: PartRow[]; quoteTotal: number; approvedTotal: number; targetTotal: number; costTotal: number;
  marginPercent: number | null; steps: { name: string; state: "done" | "current" | "todo" | "skipped"; label: string | null }[]; bills: BillRow[];
  quotations: QuotationView[]; orders: OrderView[];
}
export interface PurchasingOverview {
  jobs: { jobId: number; jobNo: string; province: string; plateNo: string; vehicle: string; insurer: string | null; parts: number; bought: number; waiting: number; approved: number; cost: number; received: number; allocated: number }[];
  creditBills: BillRow[]; balances: SupplierRow[];
}

export type StockCategory = "Paint" | "Consumables" | "Mechanical" | "Parts" | "Other";
export interface StockRow { id: number; version: number; name: string; category: StockCategory; unit: string; qty: number; reorderLevel: number; avgCost: number; value: number; status: "OK" | "Getting low" | "Reorder"; isActive: boolean;
  sellingPrice: number | null; changeWaiting: boolean }
export interface ItemChangeRow {
  id: number; itemId: number; item: string; name: string; category: StockCategory; unit: string; reorderLevel: number; sellingPrice: number | null; isActive: boolean;
  reason: string; requestedBy: string; requestedAt: string; wasName: string; wasCategory: StockCategory; wasUnit: string; wasReorderLevel: number; wasSellingPrice: number | null; wasActive: boolean;
  newCost?: number | null; wasCost?: number;
}
export interface RequestRow {
  id: number; version: number; jobId: number; province: string; plateNo: string; section: WorkSection; code: string; itemId: number; item: string; unit: string;
  quantity: number; extra: boolean; approved: boolean; reason: string; employee: string | null; state: "Waiting" | "Held" | "Issued" | "Refused"; storeNote: string; at: string;
}
export interface StoresOverview {
  stockValue: number; items: number; belowReorder: number; issuedToday: number; owedToShops: number; shopsOwed: number;
  requests: RequestRow[];
  recent: { id: number; item: string; unit: string; quantity: number; value: number; jobId: number | null; province: string | null; plateNo: string | null; section: WorkSection | null; type: string; at: string }[];
  parts: { billLineId: number; billId: number; supplier: string; billNo: string; jobId: number; province: string; plateNo: string; description: string; amount: number; receivedAt: string | null }[];
  stock: StockRow[];
}
export interface MachineRow { id: number; name: string; chargePerGram: number; isActive: boolean; bases: number; formulas: number }
export interface BaseRow { id: number; machineId: number; code: string; name: string; swatch: string; pricePerKg: number; priceFrom: string; stockItemId: number; stockKg: number; refillLevelKg: number; usedLast30Kg: number; daysLeft: number | null }
export interface FormulaHit { id: number; machineId: number; colourCode: string; name: string; variant: string; bases: number; usedThisMonth: number }
export interface MixPreview {
  formulaId: number; colourCode: string; name: string; variant: string; grams: number;
  lines: { baseId: number; code: string; name: string; swatch: string; percent: number; grams: number; pricePerKg: number; cost: number }[];
  baseCost: number; chargePerGram: number; machineCharge: number; total: number; pricesFrom: string;
}
export type CostSheetPart = "Paint" | "Denting" | "InsuranceConsumables";
export type CostRowKind = "Stock" | "Paint" | "Charge";
export interface SheetLine {
  rowId: number | null; part: CostSheetPart; kind: CostRowKind; label: string; detail: string; stockItemId: number | null; unit: string;
  quantity: number | null; issued: number; rate: number | null; amount: number; colourCode: string; colourName: string; chargeAmount: number | null;
  supplierId: number | null; billNo: string; terms: "Cash" | "Credit" | null; note: string; problem: string | null;
}
export interface LabourLineView { description: string; amount: number; bill: string; billId: number | null; employeeId: number | null; name: string }
export interface LabourView { section: WorkSection; title: string; lines: LabourLineView[]; amount: number; people: string[]; fromPanels: boolean; note: string;
  byBill: { bill: string; billId: number | null; amount: number; note: string }[] | null }
export interface CostSheetView {
  jobId: number; version: number | null; state: "Not entered" | "Entered" | "Locked";
  header: { jobNo: string; province: string; plateNo: string; make: string; model: string; customer: string; address: string; phone: string; insurer: string; jobType: JobType };
  steps: { name: string; state: "done" | "current" | "todo" | "skipped"; label: string | null }[];
  paint: SheetLine[]; denting: SheetLine[]; insurance: SheetLine[]; labour: LabourView[];
  paintTotal: number; rightTotal: number; painters: string[]; denters: string[];
  signedByStoreKeeper: boolean; signedByWorkshopManager: boolean; note: string; enteredBy: string | null; lockedBy: string | null;
  summary: { name: string; amount: number; group: string; isTotal: boolean }[]; total: number; blocking: string[]; canSave: boolean; canLock: boolean;
  bills: { id: number | null; name: string }[] | null; paintRate: number | null;
  /** Stores items on the sheet at their selling price; billed to the customer when traditional (no claim on the job). */
  selling: { itemId: number; item: string; unit: string; quantity: number; rate: number; amount: number }[] | null; traditional: boolean;
  /** The painted lines and the share of a panel each pays the painter. byPanels is false when one amount was set instead. */
  painting?: { jobVersion: number; rate: number; rateSet: boolean; byPanels: boolean;
    lines: { lineId: number; lineNo: number; description: string; bill: number | null; billName: string; work: "Paint" | "TouchUp" | null; panels: number; panelsSet: boolean }[] } | null;
}
export interface CostRow { id: number; part: CostSheetPart; label: string; detail: string; kind: CostRowKind; stockItemId: number | null; stockItemName: string | null; unit: string | null; sortOrder: number; isActive: boolean }
export interface PanelRate { panelType: string; name: string; paintRate: number; touchUpRate: number }

export type InvoiceKind = "Insurer" | "Customer";
export type ReceiptMethod = "Cash" | "Cheque" | "Bank" | "Card";
export interface ReceiptView { id: number; number: string; date: string; amount: number; method: ReceiptMethod; reference: string; chequeNo: string; chequeBank: string; chequeDate: string | null; chequeState: "InHand" | "Deposited" | "Bounced" | null; version: number; isAdvance: boolean }
export interface InvoiceView {
  id: number; version: number; number: string; kind: InvoiceKind; date: string; status: string; jobId: number; jobNo: string; province: string; plateNo: string; vehicle: string;
  billTo: string; billToLine2: string; claimNo: string; total: number; received: number; deducted: number; credited: number; balance: number; pendingOverride: string;
  lines: { estimate: string; section: Section; description: string; amount: number; report: string; items: string[] | null }[]; byEstimate: { name: string; amount: number }[];
  customerShare: number; customerName: string; otherInvoiceId: number | null; otherInvoiceNumber: string | null; otherInvoiceTotal: number | null;
  receipts: ReceiptView[]; deductions: { number: string | null; date: string; amount: number; reason: string }[]; creditNotes: { number: string | null; date: string; amount: number; reason: string }[];
  garage: { name: string; address: string; phones: string; email: string; registrationNo: string };
  customerPhone: string; customerAddress: string; make: string; model: string; issuedAt: string; discount: number; gross: number; aboveApproved: number; isSupplementary?: boolean; revisedAt?: string | null;
}
export interface InvoiceRow { id: number; number: string; kind: InvoiceKind; date: string; jobId: number; jobNo: string; province: string; plateNo: string; billTo: string; total: number; balance: number; status: string; ageDays: number }
export interface InvoiceReadiness { insurance: boolean; hasInsurerInvoice: boolean; hasCustomerBill: boolean; insurerInvoiceId: number | null; customerBillId: number | null; insurerAmount: number; customerAmount: number; pendingLines: number; advances: number; workPassedQc: boolean;
  claims: ClaimBill[]; freeServices: number; jobCharges: number; drPending: number; finishPhotosMissing: boolean; customerToBill: number; customerBills: number[] | null; costingNotLocked: boolean }
/** A part the assessor marked DR or TR, followed from his mark to its purchase. */
export interface DrPart { lineId: number; estimateId: number; estimate: string; from: string; description: string; report: string; markedOn: string | null;
  status: string; allowed: number | null; decided: boolean; bought: boolean; received: boolean }
export interface ClaimBill { estimateId: number; label: string; insurerId: number; insurer: string; claimNo: string; amount: number; pendingLines: number; invoiceId: number | null; toBill: number; invoices: number[] | null; salvageMissing: string | null }
export type ExpenseKind = "Expense" | "Worker" | "Salary" | "Advance";
export interface Period { from: string; to: string; label: string }
export interface MoneyLine { name: string; amount: number; note: string | null }
export interface ExpensesView {
  period: Period; paidOut: number; workerPayments: number; workerCount: number; workerEntries: number; daily: number; dailyEntries: number;
  stillToPay: number; workersOwed: number; billsOwed: number;
  entries: { id: number; date: string; at: string; kind: ExpenseKind; category: string; what: string; paidFrom: string; by: string; amount: number }[];
  byCategory: MoneyLine[]; stillToPayList: MoneyLine[]; workers: { employeeId: number; name: string; earned: number; paid: number; balance: number }[]; categories: string[];
}
export interface AgeRow { from: string; invoices: number; d30: number; d60: number; d90: number; over90: number; total: number; oldestInvoiceId: number | null; oldestJobNo: string | null }
export interface OutstandingView {
  owedToUs: number; insurers: number; customers: number; weOwe: number; suppliers: number; workers: number; comingIn14: number; goingOut14: number;
  ages: AgeRow[]; totals: AgeRow; weOweRows: { name: string; due: string | null; amount: number; note: string | null }[]; oldest: string | null;
}
export interface CashFlowView {
  period: Period; cashAndBank: number; opening: number; moneyIn: number; insurersIn: number; customersIn: number; moneyOut: number; suppliersOut: number; workersOut: number;
  expensesOut: number; closing: number; cash: number; bank: number; chequesInHand: number; days: { date: string; in: number; out: number }[];
  cheques: { receiptId: number; version: number; from: string; chequeNo: string; bank: string; dated: string | null; amount: number; jobNo: string }[]; ownerNet: number;
}
export interface ProfitView {
  period: Period; netProfit: number; sales: number; jobsInvoiced: number; partsMargin: number; partsSold: number; deductions: number; deductionCount: number;
  lines: MoneyLine[]; grossFromJobs: number; months: { name: string; amount: number }[]; byType: { type: string; jobs: number; gross: number }[]; byInsurer: { insurer: string; jobs: number; marginPercent: number }[];
}
export interface MoneyKpis { collectedToday: number; cashToday: number; bankToday: number; chequeToday: number; dueFromInsurers: number; insurerInvoices: number; over60: number; invoicedThisMonth: number; invoicesThisMonth: number;
  from: string | null; to: string | null; jobsIn: number; jobsFinished: number }
export interface PettyCashDay {
  date: string; float: number; opening: number; toppedUp: number; spent: number; closing: number; topUpNeeded: number; cashInHand: number;
  lines: { at: string; what: string; in: number; out: number; by: string }[];
  count: { expected: number; counted: number; difference: number; note: string; at: string; by: string } | null;
  /** What can be spent from petty cash by the person asking. */
  categories?: string[];
}
export type SupplierChequeState = "Written" | "Cleared" | "Cancelled";
export interface WrittenCheque {
  paymentId: number; chequeNo: string; chequeDate: string; writtenOn: string; amount: number; supplierId: number; paidTo: string; billNo: string;
  jobId: number | null; jobNo: string; bankAccountId: number | null; account: string; state: SupplierChequeState; stateAt: string | null;
}
export interface WorkerPayRow { employeeId: number; name: string; trade: Trade; isActive: boolean; jobs: number; earned: number; paid: number; salary: number; balance: number; deducted: number; toRecover: number; payBasis: PayBasis; advances: number; advanceOpen: number }
export interface WorkerPayView { period: Period; earned: number; paid: number; salaries: number; balance: number; workers: number; rows: WorkerPayRow[]; weeks: { from: string; to: string; amount: number }[] }

export type JobCharge = "ChargeCustomer" | "FreeService" | "CostOnly";
export interface LineSuggestion { description: string; section: Section; used: number; lastAmount: number }

export interface CustomerRow { id: number; name: string; phone: string; address: string; vehicles: number; jobs: number; lastVisit: string | null; owes: number }
export interface CustomerDetail {
  id: number; name: string; phone: string; address: string; createdAt: string; version?: number;
  vehicles: { id: number; province: string; plateNo: string; make: string; model: string; bodyType: BodyType; jobs: number; lastVisit: string | null }[];
  jobs: { id: number; jobNo: string; jobType: JobType; status: JobStatus; province: string; plateNo: string; insurer: string | null; vehicleInAt: string }[];
  bills: { id: number; number: string; kind: InvoiceKind; date: string; jobNo: string; total: number; balance: number }[];
  billed: number; owes: number;
}

export interface StatementLine { name: string; amount: number; account: number | null; note: string | null }
export interface FinanceView {
  period: { from: string; to: string; label: string };
  income: {
    revenue: StatementLine[]; grossRevenue: number; revenueDeductions: StatementLine[]; netRevenue: number;
    costOfJobs: StatementLine[]; totalCostOfJobs: number; grossProfit: number; grossMarginPercent: number;
    overheads: StatementLine[]; totalOverheads: number; netProfit: number; netMarginPercent: number;
  };
  cash: { opening: number; in: StatementLine[]; totalIn: number; out: StatementLine[]; totalOut: number; closing: number; ownerIn: number; ownerOut: number };
  balance: { assets: StatementLine[]; totalAssets: number; liabilities: StatementLine[]; totalLiabilities: number; ownerCapital: number; retainedProfit: number; totalEquity: number; balances: boolean };
  jobs: { jobId: number; jobNo: string; province: string; plateNo: string; vehicle: string; jobType: JobType; insurer: string | null; income: number; parts: number; materials: number;
    labour: number; jobExpenses: number; deductions: number; profit: number; marginPercent: number }[];
  months: { month: string; revenue: number; grossProfit: number; netProfit: number }[];
  receivable: number; payable: number; stockValue: number;
}

export interface JobExpenseLine { date: string; category: string; description: string; paidTo: string; amount: number; charge: JobCharge | null; billPrice: number | null }
export interface JobFinance {
  jobId: number; jobNo: string; jobType: JobType; categories: JobCategory[]; status: JobStatus; stage: string;
  inAt: string; outAt: string | null; province: string; plateNo: string; make: string; model: string; customer: string;
  insurers: string; advisor: string; denters: string; painters: string; paintedPanels: number; touchUps: number;
  estimated: number; approvedTotal: number; approvedInsurer: number; approvedCustomer: number; approvedOnSupplementaries: number; pendingLines: number;
  workBeforeApproval: boolean;
  dentingInsurance: number; consumablesInsurance: number; dentingPersonal: number; paintingInsurance: number; paintingPersonal: number;
  mechanicalApproved: number; partsApproved: number;
  dentingLabour: number; paintingLabour: number; mechanicalLabour: number; otherLabour: number; labourTotal: number;
  paintMaterials: number; dentingMaterials: number; consumablesCost: number; materialsTotal: number; partsCost: number;
  jobExpenses: number; commission: number; commissionTo: string; expenses: JobExpenseLine[]; costTotal: number;
  repaintLoss: number; repaintJobs: string[];
  charges: number; insurerInvoiced: number; customerInvoiced: number; invoiced: number; deductions: number; discounts: number;
  receivedCash: number; receivedCheque: number; receivedBank: number; received: number; outstanding: number; billed: boolean;
  revenue: number; revenueIsEstimate: boolean; profit: number; marginPercent: number; profitAfterRepaints: number;
  labourMargin: number; partsMargin: number;
  bills: BillProfit[] | null;
}

export interface BillProfit { bill: string; billId: number | null; panels: number; approved: number; labour: number; materials: number; parts: number; expenses: number; cost: number; profit: number; marginPercent: number }

export type SalvageStatus = "InStock" | "Sold" | "Scrapped";
export interface SalvageRow {
  id: number; version: number; description: string; jobId: number | null; jobNo: string; vehicle: string; note: string; status: SalvageStatus;
  salePrice: number | null; buyer: string; paidBy: "Cash" | "Bank" | "Cheque" | null; closedOn: string | null; closeNote: string; createdAt: string; addedBy: string;
}
export interface SalvageView { items: SalvageRow[]; inStock: number; soldThisMonth: number; canAdd: boolean; canSell: boolean; canUndo: boolean }

export interface RepaintLine { itemId: number; name: string; category: StockCategory; unit: string; quantity: number; value: number; avgCost: number; inStock: number }
export interface RepaintPainter { employeeId: number; name: string; sharePercent: number; amount: number | null; recovered: number; writtenOff: boolean }
export interface RepaintSheetView {
  jobId: number; jobNo: string; version: number | null; originalJobId: number | null; originalJobNo: string; reason: string;
  lines: RepaintLine[]; mixed: { colourCode: string; colourName: string; grams: number; value: number }[]; materialCost: number;
  savedAt: string | null; savedBy: string; note: string; deduction: number | null; decidedAt: string | null; decidedBy: string;
  painters: RepaintPainter[]; canSave: boolean; canDecide: boolean; canWriteOff: boolean;
}
export interface RepaintRow {
  jobId: number; jobNo: string; originalJobId: number | null; originalJobNo: string; province: string; plateNo: string; vehicle: string; openedAt: string;
  reason: string; status: JobStatus; materialCost: number; deduction: number | null; recovered: number; painters: string; saved: boolean; decided: boolean;
}
export interface RepaintList { rows: RepaintRow[]; materialCost: number; deducted: number; recovered: number; loss: number }

export interface SalvageReportRow {
  id: number; number: number; claimEstimateId: number; claim: string; date: string; note: string; lines: { lineId: number; description: string; quantity: number }[];
  signedDocumentId: number | null; signedAt: string | null; signedBy: string; cancelled: boolean; createdBy: string;
}
export interface SalvageReportsView {
  claims: { claimEstimateId: number; name: string; parts: { lineId: number; estimate: string; description: string; quantity: number; onReport: number | null }[]; signed: boolean }[];
  reports: SalvageReportRow[]; canMake: boolean;
}
export interface SalvageReportPrint {
  report: SalvageReportRow; jobId: number; jobNo: string; province: string; plateNo: string; make: string; customer: string; insurer: string; claimNo: string; policyNo: string; accidentDate: string | null;
}

export interface ReceivableRow { invoiceId: number; number: string; jobId: number; jobNo: string; jobMonth: string; province: string; plateNo: string; model: string; accidentDate: string | null;
  party: string; partyKind: "Insurer" | "Customer" | "Bill to"; mechanical: boolean; total: number; received: number; balance: number; partPaid: boolean; note: string; days: number }
export interface PartPayableRow { billId: number; billNo: string; jobId: number; jobNo: string; billDate: string; supplier: string; plateNo: string; model: string; insurer: string;
  total: number; paid: number; owed: number; onCheque: number; due: string | null }
export interface OutstandingDetail {
  asOf: string; fromInsurers: number; fromCustomers: number; toReceive: number; partsOwed: number; materialsOwed: number; commissionOwed: number; workersOwed: number; chequesToClear: number; toPay: number;
  receivables: ReceivableRow[]; parts: PartPayableRow[]; months: string[]; materials: { supplier: string; owed: number[]; earlier: number; total: number }[];
  materialsBoughtByMonth: number[]; materialsOwedByMonth: number[]; cheques: WrittenCheque[];
  commissions: { jobId: number; jobNo: string; plateNo: string; agent: string; agreed: number; paid: number; owed: number }[];
}
