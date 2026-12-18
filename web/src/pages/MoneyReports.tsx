import { Fragment, useState } from "react";
import { SuggestInput } from "../Suggest";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "react-router-dom";
import { ArrowLeftRight, Banknote, CalendarDays, Check, CheckCircle2, Clock, CreditCard, Download, Zap, HandCoins, HardHat, Info, Landmark, ReceiptText, TrendingDown, TrendingUp, UserRound, Wallet } from "lucide-react";
import { api, ApiError } from "../api";
import { AccountSelect, SourceSelect, accountLabel, cardLabel, sourcePayload, useBanks } from "../Banks";
import type { CashFlowView, Employee, ExpenseKind, ExpensesView, JobCharge, JobListItem, OutstandingDetail, OutstandingView, Page, PettyCashDay, PurchasingOverview, WrittenCheque } from "../types";
import { Avatar, Chip, Crumbs, Field, Modal, can, downloadCsv, fmt, fmtDate, toast, todayIso, useMe } from "../ui";

const RANGES: [string, string][] = [["today", "Today"], ["week", "Last 7 days"], ["month", "This month"]];
function RangeSeg({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  return <div className="seg">{RANGES.map(([k, l]) => <button key={k} className={value === k ? "on" : ""} onClick={() => onChange(k)}>{l}</button>)}</div>;
}
const shortDay = (iso: string) => new Date(iso).toLocaleDateString("en-GB", { weekday: "short", day: "numeric", month: "short", timeZone: "Asia/Colombo" });
const time = (iso: string) => new Date(iso).toLocaleTimeString("en-GB", { hour: "numeric", minute: "2-digit", hour12: true, timeZone: "Asia/Colombo" }).replace(":", ".");
const CAT_COLOURS = ["#1D242B", "#3D7A1C", "#8CC63F", "#B9DC8E", "#DB9A2B", "#4A7DC0", "#A3ABB3", "#D2574E"];

export function ExpensesPage() {
  const me = useMe();
  const qc = useQueryClient();
  const [range, setRange] = useState("week");
  const data = useQuery({ queryKey: ["expenses", range], queryFn: () => api.get<ExpensesView>(`/api/expenses?range=${range}`) });
  const staff = useQuery({ queryKey: ["employees"], queryFn: () => api.get<Employee[]>("/api/employees") });
  const now = useQuery({ queryKey: ["cash-flow", "today"], queryFn: () => api.get<CashFlowView>("/api/cash-flow?range=today") });
  const petty = useQuery({ queryKey: ["petty-cash"], queryFn: () => api.get<PettyCashDay>("/api/petty-cash") });
  const [kind, setKind] = useState<ExpenseKind | "Bill">("Expense");
  const bills = useQuery({ queryKey: ["purchasing"], queryFn: () => api.get<PurchasingOverview>("/api/purchasing"), enabled: kind === "Bill" });
  const [billId, setBillId] = useState("");
  const [billRef, setBillRef] = useState("");
  const openBills = (bills.data?.creditBills ?? []).filter((b) => b.balance > 0 && !b.cancelled).sort((a, b) => (a.dueDate ?? "9").localeCompare(b.dueDate ?? "9"));
  const bill = openBills.find((b) => String(b.id) === billId);
  const [f, setF] = useState({ category: "", description: "", employeeId: "", amount: "", paidFrom: "cash", paidTo: "", reference: "" });
  const banks = useBanks();
  // A shop bill can also be paid by cheque from one of the bank accounts; the bank pays it when it clears.
  const [chq, setChq] = useState({ no: "", date: todayIso(), account: "" });
  // A job expense: which job, and whether the customer pays it, gets it free, or it is only the garage's cost.
  const [forJob, setForJob] = useState(false);
  const [jobId, setJobId] = useState("");
  const [charge, setCharge] = useState<JobCharge>("ChargeCustomer");
  const [billPrice, setBillPrice] = useState("");
  const commission = kind === "Expense" && f.category === "Commission";
  const openJobs = useQuery({ queryKey: ["jobs", "open-for-expense"], queryFn: () => api.get<Page<JobListItem>>("/api/jobs?flag=open&size=100"), enabled: (forJob || f.category === "Commission") && kind === "Expense" });
  const [err, setErr] = useState<ApiError | null>(null);
  // Advances already paid to this person, taken off his salary when it is paid.
  const advance = useQuery({ queryKey: ["advance", f.employeeId], queryFn: () => api.get<{ open: number }>(`/api/employees/${f.employeeId}/advance`), enabled: !!f.employeeId && (kind === "Salary" || kind === "Advance") });
  const [off, setOff] = useState<string | null>(null);
  const advanceOff = off ?? String(advance.data?.open ?? 0);
  const payBill = useMutation({
    mutationFn: () => {
      const src = sourcePayload(f.paidFrom);
      const method = f.paidFrom === "cheque" ? "Cheque" : f.paidFrom === "cash" ? "Cash" : src.cardId ? "Card" : "Bank";
      return api.post(`/api/bills/${bill!.id}/pay`, { version: bill!.version, amount: Number(f.amount), paidOn: todayIso(), method, reference: billRef,
        bankAccountId: f.paidFrom === "cheque" ? (chq.account ? Number(chq.account) : null) : src.bankAccountId, cardId: src.cardId,
        chequeNo: f.paidFrom === "cheque" ? chq.no : null, chequeDate: f.paidFrom === "cheque" ? chq.date : null });
    },
    onSuccess: () => { for (const k of ["expenses", "cash-flow", "outstanding", "purchasing", "job-purchasing"]) qc.invalidateQueries({ queryKey: [k] }); toast("g", `Paid ${fmt(Number(f.amount))} to ${bill!.supplier}.`); setBillId(""); setBillRef(""); setF({ ...f, amount: "" }); setErr(null); },
    onError: (e) => setErr(e as ApiError),
  });
  const m = useMutation({
    mutationFn: () => api.post("/api/expenses", { kind, date: todayIso(), category: f.category, description: f.description, employeeId: f.employeeId ? Number(f.employeeId) : null, amount: Number(f.amount), ...sourcePayload(f.paidFrom), paidTo: f.paidTo, reference: f.reference,
      ...(kind === "Expense" && (forJob || commission) ? { jobId: jobId ? Number(jobId) : 0, charge: commission ? "CostOnly" : charge, billPrice: commission || charge === "CostOnly" ? null : Number(billPrice || f.amount) } : {}),
      ...(kind === "Salary" && Number(advanceOff) > 0 ? { advanceOff: Number(advanceOff) } : {}) }),
    onSuccess: () => {
      for (const k of ["expenses", "cash-flow", "outstanding", "invoicing", "finance", "petty-cash", "advance", "worker-pay"]) qc.invalidateQueries({ queryKey: [k] });
      setOff(null);
      toast("g", forJob && kind === "Expense" ? "Job expense recorded." : "Payment recorded."); setF({ ...f, description: "", amount: "" }); setBillPrice(""); setErr(null);
    },
    onError: (e) => setErr(e as ApiError),
  });
  const d = data.data;
  if (!d) return <div className="loading">Loading...</div>;
  const worker = d.workers.find((w) => String(w.employeeId) === f.employeeId);
  const total = d.byCategory.reduce((a, c) => a + c.amount, 0) || 1;
  return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Expenses"]]} /><h1>Expenses and worker payments</h1><p>Every rupee that goes out of the business, recorded once. Each entry goes to the cash flow as money out.</p></div>
        <div className="acts"><RangeSeg value={range} onChange={setRange} />
          <button className="btn" disabled={!d.entries.length} onClick={() => downloadCsv(`money-out-${d.period.from}-to-${d.period.to}.csv`, ["Date", "Time", "Type", "Category", "What", "Paid from", "Recorded by", "Amount"],
            d.entries.map((e) => [e.date, time(e.at), e.kind === "Worker" ? "Worker payment" : e.kind, e.category, e.what, e.paidFrom, e.by, e.amount.toFixed(2)]))}><Download size={17} />Export</button></div></div>
      <div className="grid kpis">
        <div className="panel kpi"><div className="lab"><HandCoins size={17} />Paid out {d.period.label.toLowerCase()}</div><div className="val">{fmt(d.paidOut)}</div><div className="sub">Shown as money out in the cash flow</div></div>
        <div className="panel kpi"><div className="lab"><HardHat size={17} />Worker payments</div><div className="val">{fmt(d.workerPayments)}</div><div className="sub">{d.workerCount} workers, {d.workerEntries} payments</div></div>
        <div className="panel kpi"><div className="lab"><ReceiptText size={17} />Daily expenses</div><div className="val">{fmt(d.daily)}</div><div className="sub">{d.dailyEntries} entries, all with a category</div></div>
        <div className="panel kpi warnk"><div className="lab"><Clock size={17} />Still to pay</div><div className="val warn">{fmt(d.stillToPay)}</div><div className="sub">Workers {fmt(d.workersOwed)}, bills {fmt(d.billsOwed)}</div></div>
      </div>
      <div className="grid" style={{ gridTemplateColumns: can(me, "ExpensesRecord") ? "380px minmax(0,1fr) 330px" : "minmax(0,1fr) 330px", alignItems: "start" }}>
        {can(me, "ExpensesRecord") ? (
          <div className="panel" style={{ padding: 20, display: "grid", gap: 14 }}>
            <b style={{ fontSize: 16 }}>Record money out</b>
            <div className="grid" style={{ gridTemplateColumns: "repeat(4,1fr)", gap: 8 }}>
              {([["Expense", "Expense", <ReceiptText size={19} key="e" />], ["Worker", "Worker", <HardHat size={19} key="w" />], ["Salary", "Salary", <UserRound size={19} key="s" />], ["Advance", "Advance", <HandCoins size={19} key="a" />]] as [ExpenseKind, string, React.ReactNode][]).map(([k, l, i]) =>
                <button key={k} className={`methodbtn ${kind === k ? "on" : ""}`} onClick={() => { setKind(k); setErr(null); if (f.paidFrom === "cheque") setF({ ...f, paidFrom: "cash" }); }}>{i}{l}</button>)}
              {can(me, "SupplierPay") ? <button className={`methodbtn ${kind === "Bill" ? "on" : ""}`} onClick={() => { setKind("Bill"); setErr(null); setF({ ...f, amount: bill ? String(bill.balance) : "", paidFrom: f.paidFrom === "petty" ? "cash" : f.paidFrom }); }}><Zap size={19} />Bill</button> : null}
            </div>
            {kind === "Bill" ? <>
              <Field label="Shop bill"><select className="inp" value={billId} onChange={(e) => { const b = openBills.find((x) => String(x.id) === e.target.value); setBillId(e.target.value); setF({ ...f, amount: b ? String(b.balance) : "" }); }}>
                <option value="">{bills.isLoading ? "Loading bills..." : openBills.length ? "Choose" : "No shop bill is owed"}</option>
                {openBills.map((b) => <option key={b.id} value={b.id}>{b.supplier}, bill {b.billNo}, {fmt(b.balance)}{b.dueDate ? `, due ${fmtDate(b.dueDate)}` : ""}</option>)}</select></Field>
              {bill ? <div className="sumbox"><div><span>Bill</span><b>{fmt(bill.total)}</b></div><div><span>Paid</span><b>{fmt(bill.paid)}</b></div><div><span>Owed</span><b className="warn">{fmt(bill.balance)}</b></div></div> : null}
              <Field label="Reference or cheque number"><input className="inp" value={billRef} onChange={(e) => setBillRef(e.target.value)} /></Field>
            </> : kind === "Expense" ? <>
              <Field label="Category" error={err?.field === "category" ? err.message : null}><select className="inp" value={f.category} onChange={(e) => { setF({ ...f, category: e.target.value }); if (e.target.value === "Commission") setForJob(true); }}><option value="">Choose</option>{d.categories.map((c) => <option key={c}>{c}</option>)}</select></Field>
              <Field label="What was it for" error={err?.field === "description" ? err.message : null}><SuggestInput field="expense.description" className="inp" value={f.description} onChange={(v) => setF({ ...f, description: v })} placeholder={forJob ? "Wheel alignment" : "Staff lunch"} /></Field>
              <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 10 }}>
                <Field label={commission ? "Commission paid to" : "Paid to (optional)"} error={err?.field === "paidTo" ? err.message : null}><SuggestInput field="expense.paidTo" className="inp" value={f.paidTo} onChange={(v) => setF({ ...f, paidTo: v })} /></Field>
                <Field label="Bill or reference (optional)" error={err?.field === "reference" ? err.message : null}><input className="inp" value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>
              </div>
              {commission ? <div className="note b">Commission is a cost of the job. It is never put on the customer's bill and comes off the job's profit.</div> : null}
              <Field label="Is this for a job?"><div className="seg" style={{ display: "flex" }}>
                <button type="button" style={{ flex: 1 }} className={!forJob ? "on" : ""} disabled={commission} onClick={() => setForJob(false)}>No, a garage expense</button>
                <button type="button" style={{ flex: 1 }} className={forJob ? "on" : ""} onClick={() => setForJob(true)}>Yes, for a job</button></div></Field>
              {forJob || commission ? <>
                <Field label="Job" error={err?.field === "jobId" ? err.message : null}><select className="inp" value={jobId} onChange={(e) => setJobId(e.target.value)}>
                  <option value="">{openJobs.isLoading ? "Loading jobs..." : "Choose the vehicle"}</option>
                  {openJobs.data?.items.map((j) => <option key={j.id} value={j.id}>{j.province} {j.plateNo}, {j.jobNo}, {j.customer}</option>)}</select></Field>
                {commission ? null : <Field label="Who pays for it" error={err?.field === "charge" ? err.message : null}><div className="radios" role="radiogroup">
                  {([["ChargeCustomer", "Charge the customer", "Added to the customer bill at the price below"],
                    ["FreeService", "Free service", "Shown on the bill at the normal price, then taken off as a discount"],
                    ["CostOnly", "Job cost only", "Not on any bill. Counted as a cost of this job"]] as [JobCharge, string, string][]).map(([v, l, t]) => (
                    <label key={v} className={`radio ${charge === v ? "on" : ""}`}><input type="radio" name="charge" checked={charge === v} onChange={() => setCharge(v)} /><span><b>{l}</b><em>{t}</em></span></label>))}
                </div></Field>}
                {charge !== "CostOnly" && !commission ? <Field label={charge === "FreeService" ? "Normal price of the service" : "Price on the customer bill"} error={err?.field === "billPrice" ? err.message : null}>
                  <input className="inp" inputMode="decimal" value={billPrice} placeholder={f.amount ? `${f.amount}, the cost` : "Same as the amount paid"} onChange={(e) => setBillPrice(e.target.value.replace(/[^0-9.]/g, ""))} /></Field> : null}
              </> : null}
            </> : <>
              <Field label={kind === "Worker" ? "Worker" : "Staff member"} error={err?.field === "employeeId" ? err.message : null}><select className="inp" value={f.employeeId} onChange={(e) => { const w = d.workers.find((x) => String(x.employeeId) === e.target.value); setF({ ...f, employeeId: e.target.value, amount: kind === "Worker" && w ? String(w.balance) : f.amount }); setOff(null); }}>
                <option value="">Choose</option>{staff.data?.filter((e) => e.isActive).map((e) => <option key={e.id} value={e.id}>{e.name}</option>)}</select></Field>
              {kind === "Advance" ? <div className="muted sm">Paid before the job is finished or the month is up. It comes off his next pay: job pay when the costing sheet books it, or his next salary.{advance.data?.open ? ` He already has ${fmt(advance.data.open)} in advances.` : ""}</div> : null}
              {kind === "Salary" && f.employeeId && (advance.data?.open ?? 0) > 0 ? <Field label={`Advance to take off (open ${fmt(advance.data!.open)})`} error={err?.field === "advanceOff" ? err.message : null}>
                <input className="inp" inputMode="decimal" value={advanceOff} onChange={(e) => setOff(e.target.value.replace(/[^0-9.]/g, ""))} />
                <div className="muted sm">Enter the cash paid now in Amount. The month's salary is that plus the advance taken off.</div></Field> : null}
              {kind === "Worker" && f.employeeId ? <div className="sumbox"><div><span>Earned</span><b>{fmt(worker?.earned ?? 0)}</b></div><div><span>Paid</span><b>{fmt(worker?.paid ?? 0)}</b></div><div><span>Balance</span><b className="warn">{fmt(worker?.balance ?? 0)}</b></div></div> : null}
            </>}
            <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
              <Field label="Amount" error={err?.field === "amount" ? err.message : null}><input className="inp" inputMode="decimal" value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value.replace(/[^0-9.]/g, "") })} /></Field>
              <Field label="Paid from">{kind === "Bill"
                ? <select className="inp" value={f.paidFrom} onChange={(e) => setF({ ...f, paidFrom: e.target.value })}>
                    <option value="cash">Cash in hand</option>
                    {banks.accounts.map((a) => <option key={a.id} value={`bank:${a.id}`}>{banks.accounts.length === 1 ? "Bank transfer" : `Bank transfer, ${a.name}`}</option>)}
                    {banks.cards.map((c) => <option key={c.id} value={`card:${c.id}`}>Card, {cardLabel(c)}</option>)}
                    <option value="cheque">Cheque</option></select>
                : <SourceSelect value={f.paidFrom === "cheque" ? "cash" : f.paidFrom} onChange={(v) => setF({ ...f, paidFrom: v })} />}</Field>
            </div>
            {kind === "Bill" && f.paidFrom === "cheque" ? <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
              <Field label="Cheque number" error={err?.field === "chequeNo" ? err.message : null}><input className="inp" value={chq.no} onChange={(e) => setChq({ ...chq, no: e.target.value })} /></Field>
              <Field label="Date on the cheque" error={err?.field === "chequeDate" ? err.message : null}><input className="inp" type="date" value={chq.date} onChange={(e) => setChq({ ...chq, date: e.target.value })} /></Field>
              <AccountSelect value={chq.account} onChange={(v) => setChq({ ...chq, account: v })} label="From which account" />
            </div> : null}
            {err && !["category", "description", "employeeId", "amount", "jobId", "charge", "billPrice"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
            {Number(f.amount) > 0 && now.data ? (() => {
              if (f.paidFrom === "cheque") return <div className="note b"><CheckCircle2 size={18} /><div>The shop is paid now. The bank account goes down when the cheque clears; it waits under Cheques written on the Accounts page.</div></div>;
              const src = sourcePayload(f.paidFrom);
              const acct = src.cardId ? banks.cards.find((c) => c.id === src.cardId)?.bankAccountId : src.bankAccountId;
              const ba = banks.accounts.find((a) => a.id === acct);
              const from = f.paidFrom === "petty" ? petty.data?.closing ?? 0 : f.paidFrom === "cash" ? now.data.cash : ba?.balance ?? now.data.bank;
              const name = f.paidFrom === "petty" ? "Petty cash" : f.paidFrom === "cash" ? "Cash in hand" : ba && banks.accounts.length > 1 ? ba.name : "Bank";
              const left = from - Number(f.amount);
              return <div className={`note ${left < 0 ? "a" : "g"}`}><CheckCircle2 size={18} /><div>{name} goes from {fmt(from)} to {fmt(left)}.{kind === "Worker" && worker ? ` ${worker.name.split(" ")[0]}'s balance becomes ${fmt(Math.max(0, worker.balance - Number(f.amount)))}.` : ""}{kind === "Bill" && bill ? ` ${bill.supplier} is owed ${fmt(Math.max(0, bill.balance - Number(f.amount)))} on this bill after.` : ""}</div></div>;
            })() : null}
            {kind === "Bill"
              ? <button className="btn pri big" disabled={!bill || !Number(f.amount) || payBill.isPending} onClick={() => payBill.mutate()}><Check size={18} />Pay the shop</button>
              : <button className="btn pri big" disabled={!Number(f.amount) || m.isPending || (kind === "Expense" && (forJob || commission) && !jobId)} onClick={() => m.mutate()}><Check size={18} />Record payment</button>}
          </div>
        ) : null}
        <div className="panel">
          <div className="hd"><h3>{range === "today" ? `Today, ${new Date().toLocaleDateString("en-GB", { weekday: "long", day: "numeric", month: "long", timeZone: "Asia/Colombo" })}` : d.period.label}</h3><div className="r">{d.entries.length} entries <b className="ink">{fmt(d.paidOut)}</b></div></div>
          {d.entries.length === 0 ? <div className="empty">Nothing paid out yet.</div> : <div className="tw"><table className="t">
            <thead><tr><th>{range === "today" ? "Time" : "Date"}</th><th>What</th><th className="r">LKR</th></tr></thead>
            <tbody>{d.entries.slice(0, 40).map((e) => <tr key={e.id}><td className="muted" style={{ whiteSpace: "nowrap" }}>{range === "today" ? time(e.at) : shortDay(e.date + "T12:00:00+05:30")}</td>
              <td><div className="row"><span className={`tile sm ${e.kind === "Expense" ? "light" : ""}`}>{e.kind === "Worker" ? <HardHat size={16} /> : e.kind === "Salary" ? <UserRound size={16} /> : e.kind === "Advance" ? <HandCoins size={16} /> : <ReceiptText size={16} />}</span>
                <div><b>{e.what}</b><div className="muted sm">{e.kind === "Worker" ? "Worker payment" : e.category}, from {e.paidFrom.toLowerCase()}{e.by ? `, by ${e.by.split(" ")[0]}` : ""}</div></div></div></td>
              <td className="r" style={{ whiteSpace: "nowrap" }}><b>{fmt(e.amount)}</b></td></tr>)}</tbody>
          </table></div>}
          {d.byCategory.length ? <div style={{ padding: "14px 20px" }}><b>{d.period.label} by category</b>
            <div className="stagebar" style={{ margin: "10px 0" }}>{d.byCategory.map((c, i) => <i key={c.name} style={{ flex: c.amount / total, background: CAT_COLOURS[i % 8] }} />)}</div>
            <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: "6px 20px" }}>{d.byCategory.map((c, i) => <div key={c.name} className="row" style={{ justifyContent: "space-between" }}><span className="row" style={{ gap: 8 }}><i className="legendsq" style={{ background: CAT_COLOURS[i % 8] }} />{c.name}</span><b>{fmt(c.amount)}</b></div>)}</div></div> : null}
        </div>
        <div style={{ display: "grid", gap: 16 }}>
          {petty.data ? <PettyCashPanel p={petty.data} /> : null}
          <div className="panel"><div className="hd"><h3>Still to pay</h3><div className="r"><Chip kind="a">{fmt(d.stillToPay)}</Chip></div></div>
            {d.stillToPayList.length === 0 ? <div className="empty">Nothing owed.</div> : d.stillToPayList.map((s) => <div key={s.name} className="lrow"><div><b>{s.name}</b><div className="muted sm">{s.note}</div></div><b>{fmt(s.amount)}</b></div>)}</div>
          <div className="panel"><div className="hd"><h3>Worker balances</h3></div>
            {d.workers.length === 0 ? <div className="empty">No worker is owed job pay.</div> : d.workers.map((w) => <div key={w.employeeId} className="lrow"><span className="row"><Avatar name={w.name} size={30} />{w.name.split(" ")[0]}</span><b>{fmt(w.balance)}</b></div>)}</div>
        </div>
      </div>
    </>
  );
}

type OutTab = "summary" | "receive" | "parts" | "materials" | "cheques";

export function OutstandingPage() {
  const nav = useNavigate();
  const data = useQuery({ queryKey: ["outstanding"], queryFn: () => api.get<OutstandingView>("/api/outstanding") });
  const detail = useQuery({ queryKey: ["outstanding", "detail"], queryFn: () => api.get<OutstandingDetail>("/api/outstanding/detail") });
  const [tab, setTab] = useState<OutTab>("summary");
  const o = data.data;
  if (!o) return <div className="loading">Loading...</div>;
  const d = detail.data;
  const tabs: [OutTab, string, number | null][] = [["summary", "Summary", null], ["receive", "To receive", d?.receivables.length ?? null], ["parts", "Spare parts to pay", d?.parts.length ?? null],
    ["materials", "Materials to pay", d?.materials.length ?? null], ["cheques", "Cheques and commission", d ? d.cheques.length + d.commissions.length : null]];
  if (tab !== "summary") return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Outstanding"]]} /><h1>Outstanding</h1><p>What is owed to the business, and what the business owes.</p></div>
        <div className="acts">{d ? <button className="btn" onClick={() => exportOutstanding(d, tab)}><Download size={17} />Export</button> : null}</div></div>
      <OutTabs tabs={tabs} tab={tab} setTab={setTab} />
      {!d ? <div className="loading">Loading...</div> : <OutstandingSection d={d} tab={tab} />}
    </>
  );
  const t = o.totals;
  const pct = (n: number) => (t.total ? Math.round((100 * n) / t.total) : 0);
  const today = todayIso();
  return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Outstanding"]]} /><h1>Outstanding</h1><p>What is owed to the business, and what the business owes, on one page.</p></div>
        <div className="acts"><button className="btn" onClick={() => downloadCsv(`outstanding-${todayIso()}.csv`, ["Side", "Name", "0 to 30 days", "31 to 60", "61 to 90", "Over 90", "Due", "Total"],
          [...o.ages.map((a) => ["Owed to us", a.from, a.d30.toFixed(2), a.d60.toFixed(2), a.d90.toFixed(2), a.over90.toFixed(2), "", a.total.toFixed(2)]),
           ...o.weOweRows.map((r) => ["We owe", r.name, "", "", "", "", r.due ?? r.note ?? "", r.amount.toFixed(2)])])}><Download size={17} />Export</button></div></div>
      <OutTabs tabs={tabs} tab={tab} setTab={setTab} />
      {d ? <div className="panel" style={{ padding: "14px 20px" }}>
        <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr)", gap: 28 }}>
          <div><b>To receive</b>
            {([["Insurers", d.fromInsurers, "receive"], ["Customers and bill to parties", d.fromCustomers, "receive"]] as [string, number, OutTab][]).map(([k, v, t]) =>
              <div key={k} className="row click" style={{ justifyContent: "space-between", padding: "6px 0" }} onClick={() => setTab(t)}><span>{k}</span><span>{fmt(v)}</span></div>)}
            <div className="row" style={{ justifyContent: "space-between", padding: "8px 0 0", borderTop: "1px solid var(--line2)" }}><b>Total to receive</b><b className="pos">{fmt(d.toReceive)}</b></div></div>
          <div><b>To pay</b>
            {([["Spare parts, by job", d.partsOwed, "parts"], ["Materials for stores", d.materialsOwed, "materials"], ["Cheques written, not cleared", d.chequesToClear, "cheques"],
               ["Agents' commission", d.commissionOwed, "cheques"], ["Workers' job pay", d.workersOwed, "summary"]] as [string, number, OutTab][]).map(([k, v, t]) =>
              <div key={k} className="row click" style={{ justifyContent: "space-between", padding: "6px 0" }} onClick={() => setTab(t)}><span>{k}</span><span>{fmt(v)}</span></div>)}
            <div className="row" style={{ justifyContent: "space-between", padding: "8px 0 0", borderTop: "1px solid var(--line2)" }}><b>Total to pay</b><b>{fmt(d.toPay)}</b></div></div>
        </div>
        <div className="row" style={{ justifyContent: "space-between", marginTop: 12, paddingTop: 10, borderTop: "1px solid var(--line)" }}><b>To receive less to pay</b><b className={d.toReceive - d.toPay < 0 ? "neg" : "pos"} style={{ fontSize: 18 }}>{fmt(d.toReceive - d.toPay)}</b></div>
      </div> : null}
      <div className="grid" style={{ gridTemplateColumns: "repeat(3, minmax(0,1fr))" }}>
        <div className="panel kpi"><div className="lab"><TrendingUp size={17} />Owed to us</div><div className="val pos">{fmt(o.owedToUs)}</div><div className="sub">Insurers {fmt(o.insurers)}, customers {fmt(o.customers)}</div></div>
        <div className="panel kpi"><div className="lab"><TrendingDown size={17} />We owe</div><div className="val">{fmt(o.weOwe)}</div><div className="sub">Shops {fmt(o.suppliers)}, workers {fmt(o.workers)}</div></div>
        <div className="panel kpi"><div className="lab"><CalendarDays size={17} />Next 14 days</div>
          <div className="row" style={{ gap: 30 }}><div><div className="sub">Coming in</div><div className="val" style={{ marginTop: 0 }}>{fmt(o.comingIn14)}</div></div><div><div className="sub">Going out</div><div className="val" style={{ marginTop: 0 }}>{fmt(o.goingOut14)}</div></div></div>
          <div className="sub">Cheques dated, and shop bills due</div></div>
      </div>
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1.3fr) minmax(0,1fr)", alignItems: "start" }}>
        <div className="panel">
          <div className="hd"><h3>Owed to us, by age</h3><div className="r">Click a row to see each invoice</div></div>
          {o.ages.length === 0 ? <div className="empty">Nothing is owed to the business.</div> : <>
            <div className="tw"><table className="t">
              <thead><tr><th>From</th><th className="r">0 to 30 days</th><th className="r">31 to 60</th><th className="r">61 to 90</th><th className="r">Over 90</th><th className="r">Total</th></tr></thead>
              <tbody>{o.ages.map((a) => <tr key={a.from} className="click" onClick={() => nav("/invoices?state=open")}><td><b>{a.from}</b><div className="muted sm">{a.invoices} {a.invoices === 1 ? "invoice" : "invoices"}</div></td>
                {[a.d30, a.d60, a.d90, a.over90].map((n, i) => <td key={i} className="r">{n ? (i >= 2 ? <Chip kind={i === 3 ? "r" : "a"}>{fmt(n)}</Chip> : fmt(n)) : <span className="muted">-</span>}</td>)}
                <td className="r"><b>{fmt(a.total)}</b></td></tr>)}
                <tr className="hl"><td><b>Total owed to us</b></td>{[t.d30, t.d60, t.d90, t.over90].map((n, i) => <td key={i} className="r"><b>{n ? fmt(n) : "-"}</b></td>)}<td className="r"><b>{fmt(t.total)}</b></td></tr></tbody>
            </table></div>
            <div style={{ padding: "14px 20px" }}>
              <div className="stagebar">{t.d30 ? <i style={{ flex: t.d30, background: "#8CC63F" }} /> : null}{t.d60 ? <i style={{ flex: t.d60, background: "#DB9A2B" }} /> : null}{t.d90 + t.over90 ? <i style={{ flex: t.d90 + t.over90, background: "#D2574E" }} /> : null}</div>
              <div className="row muted" style={{ gap: 22, marginTop: 8 }}><span>{pct(t.d30)}% under 30 days</span><span>{pct(t.d60)}% 31 to 60 days</span><span>{pct(t.d90 + t.over90)}% over 60 days</span></div>
              {o.oldest ? <div className="note a" style={{ marginTop: 12 }}><Clock size={18} /><div><b>{o.oldest.split(".")[0]}.</b>{o.oldest.slice(o.oldest.indexOf(".") + 1)}</div></div> : null}
            </div>
          </>}
        </div>
        <div className="panel">
          <div className="hd"><h3>We owe</h3><div className="r">Sorted by due date</div></div>
          {o.weOweRows.length === 0 ? <div className="empty">The business owes nothing.</div> : <div className="tw"><table className="t">
            <thead><tr><th>Owed to</th><th>Due</th><th className="r">LKR</th></tr></thead>
            <tbody>{o.weOweRows.map((r) => <tr key={r.name}><td><b>{r.name}</b></td><td>{r.due ? (r.due <= today ? <Chip kind="a">{dayName(r.due)}</Chip> : <span className="muted">{dayName(r.due)}</span>) : <span className="muted">{r.note}</span>}</td><td className="r"><b>{fmt(r.amount)}</b></td></tr>)}
              <tr className="hl"><td colSpan={2}><b>Total we owe</b></td><td className="r"><b>{fmt(o.weOwe)}</b></td></tr></tbody>
          </table></div>}
        </div>
      </div>
    </>
  );
}

function OutTabs({ tabs, tab, setTab }: { tabs: [OutTab, string, number | null][]; tab: OutTab; setTab: (t: OutTab) => void }) {
  return (
    <div className="panel jobtabs"><div className="tabs" role="tablist">
      {tabs.map(([k, label, n]) => <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? "on" : ""} onClick={() => setTab(k)}>{label}{n ? <em>{n}</em> : null}</button>)}
    </div></div>
  );
}

const monthName = (iso: string) => new Date(iso + "T00:00").toLocaleDateString("en-GB", { month: "short", year: "2-digit" });

/** The detail behind the outstanding totals, laid out the way the garage keeps its arrears sheet. */
function OutstandingSection({ d, tab }: { d: OutstandingDetail; tab: OutTab }) {
  const nav = useNavigate();
  const [party, setParty] = useState("");
  if (tab === "receive") {
    const parties = [...new Set(d.receivables.map((r) => r.party))].sort();
    const rows = d.receivables.filter((r) => !party || r.party === party);
    const groups = parties.filter((p) => !party || p === party).map((p) => ({ p, rows: rows.filter((r) => r.party === p) })).filter((g) => g.rows.length);
    return (
      <div className="panel">
        <div className="hd"><h3>To receive</h3><div className="r"><select className="inp sm" aria-label="Who pays" value={party} onChange={(e) => setParty(e.target.value)}><option value="">Everyone</option>{parties.map((p) => <option key={p}>{p}</option>)}</select></div></div>
        {rows.length === 0 ? <div className="empty">Nothing is owed to the business.</div> : <div className="tw"><table className="t compact">
          <thead><tr><th>Job no.</th><th>Month</th><th>Vehicle</th><th>Accident</th><th>Invoice</th><th>Note</th><th className="r">Invoiced</th><th className="r">Received</th><th className="r">Outstanding</th></tr></thead>
          <tbody>{groups.map((g) => <Fragment key={g.p}>
            <tr className="hl"><td colSpan={8}><b>{g.p}</b> <span className="muted sm">{g.rows[0].partyKind === "Insurer" ? "Insurer" : g.rows[0].partyKind === "Bill to" ? "Bill to party" : "Customer"}</span></td><td className="r"><b>{fmt(g.rows.reduce((a, r) => a + r.balance, 0))}</b></td></tr>
            {g.rows.map((r) => <tr key={r.invoiceId} className="click" onClick={() => nav(`/invoices/${r.invoiceId}`)}>
              <td><b>{r.jobNo}</b>{r.mechanical ? <span className="muted sm"> (M)</span> : null}</td><td>{monthName(r.jobMonth)}</td><td>{r.province}-{r.plateNo}<div className="muted sm">{r.model}</div></td>
              <td>{r.accidentDate ? fmtDate(r.accidentDate) : <span className="muted">-</span>}</td><td>{r.number}<div className="muted sm">{r.days} days</div></td>
              <td>{r.partPaid ? <Chip kind="a">Part paid</Chip> : null} <span className="sm">{r.note}</span></td>
              <td className="r">{fmt(r.total)}</td><td className="r">{r.received ? fmt(r.received) : <span className="muted">-</span>}</td><td className="r"><b>{fmt(r.balance)}</b></td></tr>)}
          </Fragment>)}
            <tr className="hl"><td colSpan={8}><b>Total to receive</b></td><td className="r"><b>{fmt(rows.reduce((a, r) => a + r.balance, 0))}</b></td></tr></tbody>
        </table></div>}
      </div>
    );
  }
  if (tab === "parts") {
    const shops = [...new Set(d.parts.map((r) => r.supplier))].sort();
    return (
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 300px", alignItems: "start" }}>
        <div className="panel">
          <div className="hd"><h3>Spare parts bought on credit, by job</h3></div>
          {d.parts.length === 0 ? <div className="empty">No spare part bill is owed.</div> : <div className="tw"><table className="t compact">
            <thead><tr><th>Job no.</th><th>Bill date</th><th>Shop</th><th>Vehicle</th><th>Insurer</th><th>Bill no.</th><th className="r">Bill</th><th className="r">Owed</th></tr></thead>
            <tbody>{d.parts.map((r) => <tr key={r.billId} className="click" onClick={() => nav(`/jobs/${r.jobId}?tab=parts`)}>
              <td><b>{r.jobNo}</b></td><td>{fmtDate(r.billDate)}</td><td>{r.supplier}</td><td>{r.plateNo}<div className="muted sm">{r.model}</div></td><td>{r.insurer || <span className="muted">Personal</span>}</td>
              <td>{r.billNo}{r.onCheque ? <div><Chip kind="b">Cheque {fmt(r.onCheque)} to clear</Chip></div> : null}</td><td className="r">{fmt(r.total)}</td><td className="r"><b>{fmt(r.owed)}</b></td></tr>)}
              <tr className="hl"><td colSpan={7}><b>Total</b></td><td className="r"><b>{fmt(d.partsOwed)}</b></td></tr></tbody>
          </table></div>}
        </div>
        <div className="panel"><div className="hd"><h3>By shop</h3></div>
          {shops.map((s) => <div key={s} className="lrow"><span>{s}</span><b>{fmt(d.parts.filter((r) => r.supplier === s).reduce((a, r) => a + r.owed, 0))}</b></div>)}</div>
      </div>
    );
  }
  if (tab === "materials") return (
    <div className="panel">
      <div className="hd"><h3>Materials for stores, owed by shop and month</h3><div className="r muted sm">Month of the shop bill</div></div>
      {d.materials.length === 0 ? <div className="empty">No stores bill is owed.</div> : <div className="tw"><table className="t compact">
        <thead><tr><th>Shop</th>{d.materials.some((m) => m.earlier) ? <th className="r">Earlier</th> : null}{d.months.map((m) => <th key={m} className="r">{monthName(m)}</th>)}<th className="r">Owed</th></tr></thead>
        <tbody>{d.materials.map((m) => <tr key={m.supplier}><td><b>{m.supplier}</b></td>{d.materials.some((x) => x.earlier) ? <td className="r">{m.earlier ? fmt(m.earlier) : <span className="muted">-</span>}</td> : null}
          {m.owed.map((v, i) => <td key={i} className="r">{v ? fmt(v) : <span className="muted">-</span>}</td>)}<td className="r"><b>{fmt(m.total)}</b></td></tr>)}
          <tr className="hl"><td><b>Owed</b></td>{d.materials.some((m) => m.earlier) ? <td className="r"><b>{fmt(d.materials.reduce((a, m) => a + m.earlier, 0))}</b></td> : null}
            {d.materialsOwedByMonth.map((v, i) => <td key={i} className="r"><b>{v ? fmt(v) : "-"}</b></td>)}<td className="r"><b>{fmt(d.materialsOwed)}</b></td></tr>
          <tr><td className="muted">Bought in the month</td>{d.materials.some((m) => m.earlier) ? <td /> : null}{d.materialsBoughtByMonth.map((v, i) => <td key={i} className="r muted">{v ? fmt(v) : "-"}</td>)}<td /></tr></tbody>
      </table></div>}
    </div>
  );
  return (
    <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr)", alignItems: "start" }}>
      <div className="panel"><div className="hd"><h3>Cheques to pay</h3><div className="r"><b>{fmt(d.chequesToClear)}</b></div></div>
        {d.cheques.length === 0 ? <div className="empty">No cheque is waiting to clear.</div> : d.cheques.map((c) => <div key={c.paymentId} className="lrow"><div><b>{c.paidTo}</b>
          <div className="muted sm">Cheque {c.chequeNo}, dated {fmtDate(c.chequeDate)}{c.jobNo ? `, ${c.jobNo}` : ""}{c.account ? `, ${c.account}` : ""}</div></div><b>{fmt(c.amount)}</b></div>)}
        <div className="muted sm" style={{ padding: "10px 20px" }}>Mark a cheque cleared or cancelled in Cash flow.</div></div>
      <div className="panel"><div className="hd"><h3>Agents' commission</h3><div className="r"><b>{fmt(d.commissionOwed)}</b></div></div>
        {d.commissions.length === 0 ? <div className="empty">No commission is owed.</div> : d.commissions.map((c) => <div key={c.jobId} className="lrow click" onClick={() => nav(`/jobs/${c.jobId}?tab=details`)}>
          <div><b>{c.agent}</b><div className="muted sm">{c.jobNo}, {c.plateNo}. Agreed {fmt(c.agreed)}{c.paid ? `, paid ${fmt(c.paid)}` : ""}</div></div><b>{fmt(c.owed)}</b></div>)}
        <div className="muted sm" style={{ padding: "10px 20px" }}>Pay it in Expenses as Commission on the job.</div></div>
    </div>
  );
}

function exportOutstanding(d: OutstandingDetail, tab: OutTab) {
  if (tab === "receive") downloadCsv(`to-receive-${d.asOf}.csv`, ["Job no.", "Month", "Vehicle", "Model", "Accident date", "Who pays", "Invoice", "Note", "Invoiced", "Received", "Outstanding"],
    d.receivables.map((r) => [r.jobNo + (r.mechanical ? " (M)" : ""), monthName(r.jobMonth), `${r.province}-${r.plateNo}`, r.model, r.accidentDate ?? "", r.party, r.number, r.note, r.total.toFixed(2), r.received.toFixed(2), r.balance.toFixed(2)]));
  else if (tab === "parts") downloadCsv(`spare-parts-to-pay-${d.asOf}.csv`, ["Job no.", "Bill date", "Shop", "Vehicle", "Model", "Insurer", "Bill no.", "Bill", "Cheque to clear", "Owed"],
    d.parts.map((r) => [r.jobNo, r.billDate, r.supplier, r.plateNo, r.model, r.insurer, r.billNo, r.total.toFixed(2), r.onCheque.toFixed(2), r.owed.toFixed(2)]));
  else if (tab === "materials") downloadCsv(`materials-to-pay-${d.asOf}.csv`, ["Shop", "Earlier", ...d.months.map(monthName), "Owed"],
    d.materials.map((m) => [m.supplier, m.earlier.toFixed(2), ...m.owed.map((v) => v.toFixed(2)), m.total.toFixed(2)]));
  else downloadCsv(`cheques-and-commission-${d.asOf}.csv`, ["Kind", "To", "Reference", "Date", "Amount"],
    [...d.cheques.map((c) => ["Cheque", c.paidTo, c.chequeNo, c.chequeDate, c.amount.toFixed(2)]), ...d.commissions.map((c) => ["Commission", c.agent, c.jobNo, "", c.owed.toFixed(2)])]);
}

/** Reports show whole rupees. The ledger keeps cents. */
const dayName = (iso: string) => new Date(iso + "T00:00").toLocaleDateString("en-GB", { weekday: "short", day: "numeric", month: "short" });

export function CashFlowPage() {
  const me = useMe();
  const qc = useQueryClient();
  const [range, setRange] = useState("week");
  const [moving, setMoving] = useState(false);
  const data = useQuery({ queryKey: ["cash-flow", range], queryFn: () => api.get<CashFlowView>(`/api/cash-flow?range=${range}`) });
  const owed = useQuery({ queryKey: ["outstanding"], queryFn: () => api.get<OutstandingView>("/api/outstanding") });
  const banks = useBanks();
  const [depositTo, setDepositTo] = useState("");
  const cheque = useMutation({
    mutationFn: ({ id, version, to }: { id: number; version: number; to: "deposit" | "bounced" }) =>
      api.post(`/api/receipts/${id}/${to}`, { version, bankAccountId: to === "deposit" && depositTo ? Number(depositTo) : null }),
    onSuccess: (_, v) => { for (const k of ["cash-flow", "outstanding", "invoice", "banks"]) qc.invalidateQueries({ queryKey: [k] }); toast("g", v.to === "deposit" ? "Cheque deposited." : "Cheque marked as returned. The amount is owed again."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const c = data.data;
  if (!c) return <div className="loading">Loading...</div>;
  const days = c.days.length > 14 ? c.days.slice(-14) : c.days;
  const peak = Math.max(1, ...days.map((d) => Math.max(d.in, d.out)));
  const step = niceStep(peak / 2);
  const top = Math.max(step * 2, Math.ceil(peak / step) * step);
  const other = Math.round((c.closing - c.opening - c.insurersIn - c.customersIn + c.suppliersOut + c.workersOut + c.expensesOut - c.ownerNet) * 100) / 100;
  const lines: [string, number, boolean][] = [["Opening balance", c.opening, false], ["Insurance company payments", c.insurersIn, true], ["Customer payments", c.customersIn, true],
    ["Shop payments", -c.suppliersOut || 0, false], ["Worker and salary payments", -c.workersOut || 0, false], ["Daily expenses", -c.expensesOut || 0, false]];
  if (c.ownerNet) lines.push(["Owner's money in or out", c.ownerNet, c.ownerNet > 0]);
  if (other) lines.push(["Returned cheques and other", other, false]);
  const today = todayIso();
  const next = c.cheques.find((q) => q.dated);
  return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Accounts"]]} /><h1>Cash flow</h1><p>Money in and out, and where it is now.</p></div>
        <div className="acts"><RangeSeg value={range} onChange={setRange} />
          {can(me, "ExpensesRecord") || can(me, "OwnerMoney") ? <button className="btn" onClick={() => setMoving(true)}><ArrowLeftRight size={17} />Move money</button> : null}
          <button className="btn" onClick={() => downloadCsv(`cash-flow-${c.period.from}-to-${c.period.to}.csv`, ["Date", "Money in", "Money out"], c.days.map((d) => [d.date, d.in.toFixed(2), d.out.toFixed(2)]))}><Download size={17} />Export</button></div></div>
      <div className="grid kpis">
        <div className="panel kpi"><div className="lab"><Wallet size={17} />Cash and bank now</div><div className={`val ${c.cashAndBank < 0 ? "neg" : ""}`}>{fmt(c.cashAndBank)}</div><div className="sub">Started the period at {fmt(c.opening)}</div></div>
        <div className="panel kpi"><div className="lab"><TrendingUp size={17} />Money in</div><div className="val pos">{fmt(c.moneyIn)}</div><div className="sub">Insurers {fmt(c.insurersIn)}, customers {fmt(c.customersIn)}</div></div>
        <div className="panel kpi"><div className="lab"><TrendingDown size={17} />Money out</div><div className="val">{fmt(c.moneyOut)}</div><div className="sub">Shops, workers and expenses</div></div>
        <div className="panel kpi"><div className="lab"><Landmark size={17} />Cheques to deposit</div><div className="val">{fmt(c.chequesInHand)}</div><div className="sub">{c.cheques.length} {c.cheques.length === 1 ? "cheque" : "cheques"}{next?.dated ? (next.dated <= today ? ", one can be banked now" : `, next on ${new Date(next.dated + "T00:00").toLocaleDateString("en-GB", { weekday: "long" })}`) : ""}</div></div>
      </div>
      {c.cashAndBank < 0 ? <div className="note a"><Info size={18} /><div><b>Cash and bank show less than zero.</b> Record the cash in hand and bank balance the business started with, using Move money, then owner's money in.</div></div> : null}
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 420px", alignItems: "start" }}>
        <div className="panel">
          <div className="hd"><h3>Daily money in and out</h3><div className="r row" style={{ gap: 14 }}><span className="row" style={{ gap: 6 }}><i className="legendsq" style={{ background: "#8CC63F" }} />In</span><span className="row" style={{ gap: 6 }}><i className="legendsq" style={{ background: "#1D242B" }} />Out</span><span>LKR thousands</span></div></div>
          <div className="chartbox">
            <div className="gridline" style={{ bottom: "100%" }}><span>{fmt(top / 1000)}</span></div>
            <div className="gridline" style={{ bottom: "50%" }}><span>{fmt(top / 2000)}</span></div>
            <div className="bars" role="img" aria-label="Money in and out by day">
              {days.map((d) => <div key={d.date} className="barday" title={`${dayName(d.date)}: in ${fmt(d.in)}, out ${fmt(d.out)}`}>
                <div className="barpair"><i style={{ height: `${(100 * d.in) / top}%`, background: "#8CC63F" }} /><i style={{ height: `${(100 * d.out) / top}%`, background: "#1D242B" }} /></div>
                <span>{new Date(d.date + "T00:00").toLocaleDateString("en-GB", days.length > 8 ? { day: "numeric" } : { weekday: "short", day: "numeric" })}</span></div>)}
            </div>
          </div>
          <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", padding: "4px 20px 18px" }}>
            <div className="note g"><CheckCircle2 size={18} />Every receipt, shop bill, worker payment and expense reaches the cash book on its own.</div>
            {owed.data?.oldest ? <div className="note a"><Clock size={18} />{owed.data.oldest}</div> : <div className="note b"><Info size={18} />Cheques count as money in when they are deposited.</div>}
          </div>
        </div>
        <div style={{ display: "grid", gap: 16 }}>
          <div className="panel" style={{ padding: "16px 20px" }}>
            <b style={{ fontSize: 16 }}>{c.period.label}</b>
            {lines.map(([n, v, plus]) => <div key={n} className="row" style={{ justifyContent: "space-between", padding: "8px 0", borderBottom: "1px solid var(--line2)" }}><span>{n}</span><b className={plus && v ? "pos" : ""}>{plus && v ? "+" : ""}{fmt(v)}</b></div>)}
            <div className="row" style={{ justifyContent: "space-between", paddingTop: 10 }}><b style={{ fontSize: 16 }}>Closing balance</b><b style={{ fontSize: 16 }}>{fmt(c.closing)}</b></div>
          </div>
          <div className="panel" style={{ padding: "16px 20px" }}>
            <b style={{ fontSize: 16 }}>Where the money is</b>
            {banks.accounts.length > 1 ? banks.accounts.map((a) => <div key={a.id} className="row" style={{ justifyContent: "space-between", padding: "8px 0" }}><span className="row"><Landmark size={18} />{accountLabel(a)}</span><b>{fmt(a.balance)}</b></div>)
              : <div className="row" style={{ justifyContent: "space-between", padding: "10px 0" }}><span className="row"><Landmark size={18} />Bank</span><b>{fmt(c.bank)}</b></div>}
            <div className="row" style={{ justifyContent: "space-between", padding: "4px 0" }}><span className="row"><Banknote size={18} />Cash in hand</span><b>{fmt(c.cash)}</b></div>
            {banks.cards.filter((k) => k.kind === "Credit").map((k) => <div key={k.id} className="row" style={{ justifyContent: "space-between", padding: "8px 0", borderTop: "1px solid var(--line2)", marginTop: 4 }}>
              <span className="row"><CreditCard size={18} />Owed on {cardLabel(k)}</span><b className={k.owed > 0 ? "neg" : ""}>{fmt(k.owed)}</b></div>)}
          </div>
          <div className="panel">
            <div className="hd"><h3>Cheques to deposit</h3></div>
            {c.cheques.length && can(me, "ReceiptsRecord") ? <div style={{ padding: "0 20px" }}><AccountSelect value={depositTo} onChange={setDepositTo} label="Deposit into" /></div> : null}
            {c.cheques.length === 0 ? <div className="empty">No cheques in hand.</div> : c.cheques.map((q) => {
              const early = (q.dated ?? "") > today;
              return (
                <div key={q.receiptId} className="lrow"><div><b>{q.from}</b><div className="muted sm">Dated {q.dated ? dayName(q.dated) : "-"}, {q.bank} {q.chequeNo}</div></div>
                  <div style={{ textAlign: "right" }}><b>{fmt(q.amount)}</b>{can(me, "ReceiptsRecord") ? <div className="row" style={{ gap: 6, marginTop: 4, justifyContent: "flex-end" }}>
                    <button className="btn sm" disabled={cheque.isPending} onClick={() => cheque.mutate({ id: q.receiptId, version: q.version, to: "bounced" })}>Returned</button>
                    {early ? null : <button className="btn sm pri" disabled={cheque.isPending} onClick={() => cheque.mutate({ id: q.receiptId, version: q.version, to: "deposit" })}>Deposited</button>}</div> : null}</div></div>
              );
            })}
          </div>
        </div>
      </div>
          {can(me, "SupplierPay") || can(me, "MoneyView") ? <ChequesWrittenPanel /> : null}
      {moving ? <MoveMoney cash={c.cash} bank={c.bank} onClose={() => setMoving(false)} /> : null}
    </>
  );
}

function niceStep(n: number) {
  const p = Math.pow(10, Math.floor(Math.log10(Math.max(1, n))));
  return [1, 2, 2.5, 5, 10].map((m) => m * p).find((x) => x >= n) ?? 10 * p;
}

function MoveMoney({ cash, bank, onClose, start }: { cash: number; bank: number; onClose: () => void; start?: string }) {
  const me = useMe();
  const qc = useQueryClient();
  const credit = useBanks().cards.filter((k) => k.kind === "Credit");
  const kinds: [string, string, string][] = [
    ...(can(me, "OwnerMoney") ? [["OwnerIn", "Owner puts money in", "Also used once for the cash the business started with"], ["OwnerOut", "Owner takes cash", "Comes out of cash in hand"]] as [string, string, string][] : []),
    ...(can(me, "ExpensesRecord") ? [["CashToBank", "Cash banked", `Cash in hand now ${fmt(cash)}`], ["BankToCash", "Cash drawn from the bank", `Bank now ${fmt(bank)}`],
      ["BankToPetty", "Petty cash topped up from the bank", "Drawn from a bank account straight into petty cash"]] as [string, string, string][] : []),
    ...(can(me, "ExpensesRecord") && credit.length ? [["PayCreditCard", "Credit card bill paid", "From a bank account, for what was spent on the card"]] as [string, string, string][] : []),
  ];
  const [kind, setKind] = useState(start && kinds.some((k) => k[0] === start) ? start : kinds[0][0]);
  const [card, setCard] = useState("");
  const [amount, setAmount] = useState("");
  const [note, setNote] = useState("");
  const [account, setAccount] = useState("");
  const [err, setErr] = useState<ApiError | null>(null);
  const m = useMutation({
    mutationFn: () => api.post("/api/cash-moves", { kind, date: todayIso(), amount: Number(amount), note, bankAccountId: account ? Number(account) : null,
      cardId: kind === "PayCreditCard" ? Number(card || credit[0]?.id) : null }),
    onSuccess: () => { ["cash-flow", "banks", "petty-cash"].forEach((k) => qc.invalidateQueries({ queryKey: [k] })); toast("g", "Recorded."); onClose(); },
    onError: (e) => setErr(e as ApiError),
  });
  return (
    <Modal title="Move money" onClose={onClose} width={480}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted">Money that is not income or a cost. It changes where the money is, and is kept in the audit log.</p>
        <div style={{ display: "grid", gap: 8 }}>{kinds.map(([k, l, sub]) => <label key={k} className={`typecard ${kind === k ? "on" : ""}`} style={{ cursor: "pointer" }}>
          <input type="radio" className="sr" name="move" checked={kind === k} onChange={() => { setKind(k); setErr(null); }} /><div><b>{l}</b><div className="muted sm">{sub}</div></div></label>)}</div>
        <Field label="Amount" error={err?.field === "amount" ? err.message : null}><input className="inp" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
        {kind === "PayCreditCard" ? <Field label="Card" error={err?.field === "cardId" ? err.message : null}><select className="inp" value={card} onChange={(e) => setCard(e.target.value)}>
          {credit.map((k) => <option key={k.id} value={k.id}>{cardLabel(k)}, owed {fmt(k.owed)}</option>)}</select></Field> : null}
        {kind.includes("Bank") || kind === "PayCreditCard" ? <AccountSelect value={account} onChange={setAccount} label={kind === "PayCreditCard" ? "Paid from" : "Bank account"} /> : null}
        <Field label="Note"><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} placeholder="Deposit slip number" /></Field>
        {err && err.field !== "amount" && err.field !== "cardId" ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button><button className="btn pri" disabled={!Number(amount) || m.isPending} onClick={() => m.mutate()}>Record</button></div>
      </div>
    </Modal>
  );
}

/**
 * Petty cash for today. The garage keeps a fixed float; small expenses come out of it and it is topped up from cash in
 * hand or the bank back to the float. Anything over the float can be put back to cash in hand. At the end of the day
 * the cash is counted and any difference is recorded.
 */
export function PettyCashPanel({ p }: { p: PettyCashDay }) {
  const me = useMe();
  const qc = useQueryClient();
  const banks = useBanks();
  const [from, setFrom] = useState<"cash" | "bank">("cash");
  const [account, setAccount] = useState("");
  const [counting, setCounting] = useState(false);
  // Any amount can be topped up; it starts at what brings petty cash back to the float.
  const [topUp, setTopUp] = useState("");
  const [counted, setCounted] = useState("");
  const [note, setNote] = useState("");
  const [err, setErr] = useState<ApiError | null>(null);
  const refresh = () => ["petty-cash", "cash-flow", "expenses", "money-kpis", "banks"].forEach((k) => qc.invalidateQueries({ queryKey: [k] }));
  const move = useMutation({
    mutationFn: (x: { kind: "CashToPetty" | "PettyToCash" | "BankToPetty"; amount: number }) =>
      api.post("/api/cash-moves", { kind: x.kind, date: todayIso(), amount: x.amount, note: "", bankAccountId: x.kind === "BankToPetty" && account ? Number(account) : null }),
    onSuccess: (_, x) => { refresh(); setTopUp(""); toast("g", x.kind === "PettyToCash" ? `${fmt(x.amount)} put back to cash in hand.` : `Petty cash topped up by ${fmt(x.amount)}.`); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const count = useMutation({
    mutationFn: () => api.post("/api/petty-cash/count", { date: p.date, counted: Number(counted), note }),
    onSuccess: () => { refresh(); toast("g", "Petty cash counted."); setCounting(false); },
    onError: (e) => setErr(e as ApiError),
  });
  const over = p.float > 0 ? Math.max(0, p.closing - p.float) : 0;
  const diff = counted === "" ? 0 : Math.round((Number(counted) - p.closing) * 100) / 100;
  // Accounts, or whoever keeps the petty cash (the front desk). Only today's petty cash can be topped up or counted.
  const canRecord = (can(me, "ExpensesRecord") || can(me, "PettyCash")) && p.date === todayIso();
  const topUpAmount = topUp === "" ? p.topUpNeeded : Number(topUp);
  const short = from === "cash" && p.cashInHand < topUpAmount;
  return (
    <div className="panel">
      <div className="hd"><h3>{p.date === todayIso() ? "Petty cash today" : `Petty cash on ${fmtDate(p.date)}`}</h3><div className="r"><b>{fmt(p.closing)}</b></div></div>
      <div style={{ padding: "4px 20px 12px" }}>
        {[["Float", p.float], ["Start of the day", p.opening], ["Topped up", p.toppedUp], ["Spent", p.spent]].map(([k, v]) => (
          <div key={k as string} className="row" style={{ justifyContent: "space-between", padding: "4px 0" }}><span className="muted">{k}</span><span>{fmt(v as number)}</span></div>))}
        {p.float === 0 ? <div className="muted sm" style={{ marginTop: 6 }}>Set the petty cash float in Settings to see how much to top up each day.</div> : null}
        {canRecord ? <div style={{ borderTop: "1px solid var(--line)", marginTop: 10, paddingTop: 10 }}>
          <b>Top up</b>
          {banks.accounts.length ? <div className="seg" style={{ display: "flex", marginTop: 10 }}>
            <button style={{ flex: 1 }} className={from === "cash" ? "on" : ""} onClick={() => setFrom("cash")}>From cash in hand</button>
            <button style={{ flex: 1 }} className={from === "bank" ? "on" : ""} onClick={() => setFrom("bank")}>From the bank</button></div> : null}
          {from === "bank" ? <div style={{ marginTop: 8 }}><AccountSelect value={account} onChange={setAccount} label="Bank account" /></div> : null}
          <div style={{ marginTop: 8 }}><Field label={p.topUpNeeded > 0 ? `Amount (${fmt(p.topUpNeeded)} brings it back to the float)` : "Amount"}>
            <input className="inp" inputMode="decimal" value={topUp === "" && p.topUpNeeded > 0 ? String(p.topUpNeeded) : topUp}
              onChange={(e) => setTopUp(e.target.value.replace(/[^0-9.]/g, ""))} placeholder="0.00" /></Field></div>
          <button className="btn pri" style={{ width: "100%", marginTop: 10 }} disabled={move.isPending || short || !(topUpAmount > 0)}
            onClick={() => move.mutate({ kind: from === "bank" ? "BankToPetty" : "CashToPetty", amount: topUpAmount })}>
            Top up {topUpAmount > 0 ? fmt(topUpAmount) : ""} from {from === "bank" ? "the bank" : "cash in hand"}</button>
          {short ? <div className="muted sm" style={{ marginTop: 6 }}>Cash in hand has only {fmt(p.cashInHand)}.</div> : null}
        </div> : null}
        {canRecord && over > 0 ? (
          <button className="btn" style={{ width: "100%", marginTop: 10 }} disabled={move.isPending} onClick={() => move.mutate({ kind: "PettyToCash", amount: over })}>Put {fmt(over)} over the float back to cash in hand</button>) : null}
        {p.count ? <div className={`note ${p.count.difference === 0 ? "g" : "a"}`} style={{ marginTop: 10 }}><Check size={18} /><div>
          <b>Counted {fmt(p.count.counted)}</b>{p.count.difference === 0 ? ", matches the books." : `, ${fmt(Math.abs(p.count.difference))} ${p.count.difference < 0 ? "short" : "over"}: ${p.count.note}`}
          <div className="muted sm">{p.count.by.split(" ")[0]}, {new Date(p.count.at).toLocaleTimeString("en-GB", { hour: "numeric", minute: "2-digit", timeZone: "Asia/Colombo" })}</div></div></div>
          : canRecord && !counting ? <button className="btn" style={{ width: "100%", marginTop: 10 }} onClick={() => { setCounting(true); setCounted(""); setNote(""); setErr(null); }}>Count petty cash</button> : null}
        {counting && !p.count ? <div style={{ display: "grid", gap: 8, marginTop: 10 }}>
          <Field label="Cash counted" error={err?.field === "counted" ? err.message : null}><input className="inp" inputMode="decimal" autoFocus value={counted} onChange={(e) => setCounted(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
          {counted !== "" ? <div className={`muted sm ${diff ? "neg" : ""}`}>{diff === 0 ? "Matches the books." : `${fmt(Math.abs(diff))} ${diff < 0 ? "short" : "over"} against ${fmt(p.closing)} in the books.`}</div> : null}
          {diff !== 0 ? <Field label="Why" error={err?.field === "note" ? err.message : null}><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} placeholder="Bill not entered" /></Field> : null}
          {err && !["counted", "note"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
          <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={() => setCounting(false)}>Cancel</button>
            <button className="btn pri" disabled={counted === "" || count.isPending || (diff !== 0 && !note.trim())} onClick={() => count.mutate()}>Save count</button></div>
        </div> : null}
      </div>
      {p.lines.length ? <div style={{ borderTop: "1px solid var(--line)" }}>{p.lines.map((l, i) => (
        <div key={i} className="lrow"><div><b>{l.what}</b><div className="muted sm">{new Date(l.at).toLocaleTimeString("en-GB", { hour: "numeric", minute: "2-digit", timeZone: "Asia/Colombo" })}{l.by ? `, ${l.by.split(" ")[0]}` : ""}</div></div>
          <b className={l.out ? "neg" : "pos"}>{l.out ? `-${fmt(l.out)}` : `+${fmt(l.in)}`}</b></div>))}</div> : null}
    </div>
  );
}

/** Cheques written to shops that the bank has not paid yet. Each is marked cleared when it shows on the statement, or cancelled. */
function ChequesWrittenPanel() {
  const me = useMe();
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ["cheques-written"], queryFn: () => api.get<WrittenCheque[]>("/api/cheques-written?open=true") });
  const act = useMutation({
    mutationFn: ({ id, to }: { id: number; to: "cleared" | "cancelled" }) => api.post(`/api/cheques-written/${id}/${to}`, { date: todayIso() }),
    onSuccess: (_, v) => {
      ["cheques-written", "cash-flow", "banks", "purchasing", "outstanding"].forEach((k) => qc.invalidateQueries({ queryKey: [k] }));
      toast("g", v.to === "cleared" ? "Cheque cleared. The bank balance is updated." : "Cheque cancelled. The shop is owed the amount again.");
    },
    onError: (e) => toast("r", (e as Error).message),
  });
  const rows = list.data ?? [];
  const total = rows.reduce((t, r) => t + r.amount, 0);
  const today = todayIso();
  return (
    <div className="panel">
      <div className="hd"><h3>Cheques written, not cleared</h3>{rows.length ? <div className="r"><b>{fmt(total)}</b></div> : null}</div>
      {rows.length === 0 ? <div className="empty">No cheques waiting to clear.</div> : rows.map((q) => (
        <div key={q.paymentId} className="lrow"><div><b>{q.paidTo}</b><div className="muted sm">Cheque {q.chequeNo}, dated {fmtDate(q.chequeDate)}, bill {q.billNo}{q.jobNo ? `, ${q.jobNo}` : ""}{q.account ? `, ${q.account}` : ""}</div></div>
          <div style={{ textAlign: "right" }}><b>{fmt(q.amount)}</b>{can(me, "SupplierPay") ? <div className="row" style={{ gap: 6, marginTop: 4, justifyContent: "flex-end" }}>
            <button className="btn sm" disabled={act.isPending} onClick={() => { if (confirm(`Cancel cheque ${q.chequeNo}? ${q.paidTo} will be owed ${fmt(q.amount)} again.`)) act.mutate({ id: q.paymentId, to: "cancelled" }); }}>Cancel</button>
            {q.chequeDate > today ? null : <button className="btn sm pri" disabled={act.isPending} onClick={() => act.mutate({ id: q.paymentId, to: "cleared" })}>Cleared</button>}</div> : null}</div></div>))}
    </div>
  );
}

/**
 * Petty cash for the person who keeps it (the front desk): today's float, topping it up from cash in hand or a bank
 * account, spending from it, and the count at the end of the day. Any earlier day can be looked at, with every top up and
 * every expense, who did it and when.
 */
export function PettyCashPage() {
  const me = useMe();
  const qc = useQueryClient();
  const [day, setDay] = useState(todayIso());
  const petty = useQuery({ queryKey: ["petty-cash", day], queryFn: () => api.get<PettyCashDay>(`/api/petty-cash?date=${day}`) });
  const [f, setF] = useState({ category: "", description: "", paidTo: "", reference: "", amount: "" });
  const [forJob, setForJob] = useState(false);
  const [jobId, setJobId] = useState("");
  const [charge, setCharge] = useState<JobCharge>("CostOnly");
  const [billPrice, setBillPrice] = useState("");
  const [err, setErr] = useState<ApiError | null>(null);
  const openJobs = useQuery({ queryKey: ["jobs", "open-for-expense"], queryFn: () => api.get<Page<JobListItem>>("/api/jobs?flag=open&size=100"), enabled: forJob });
  const p = petty.data;
  const today = day === todayIso();
  const mayRecord = can(me, "ExpensesRecord") || can(me, "PettyCash");
  const spend = useMutation({
    mutationFn: () => api.post("/api/expenses", { kind: "Expense", date: todayIso(), category: f.category, description: f.description, employeeId: null,
      amount: Number(f.amount), ...sourcePayload("petty"), paidTo: f.paidTo, reference: f.reference,
      ...(forJob ? { jobId: jobId ? Number(jobId) : 0, charge, billPrice: charge === "CostOnly" ? null : Number(billPrice || f.amount) } : {}) }),
    onSuccess: () => {
      for (const k of ["petty-cash", "expenses", "cash-flow", "invoicing", "finance"]) qc.invalidateQueries({ queryKey: [k] });
      toast("g", `${fmt(Number(f.amount))} spent from petty cash.`);
      setF({ ...f, description: "", paidTo: "", reference: "", amount: "" }); setBillPrice(""); setErr(null);
    },
    onError: (e) => setErr(e as ApiError),
  });
  const over = p ? Number(f.amount || 0) > p.closing : false;
  return (
    <div className="page">
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Petty cash"]]} /><h1>Petty cash</h1>
        <p>Top it up from cash in hand or the bank, record what is spent, and count it at the end of the day. Every entry shows who made it.</p></div>
        <div className="acts"><input className="inp" type="date" aria-label="Day" value={day} max={todayIso()} onChange={(e) => setDay(e.target.value || todayIso())} /></div>
      </div>
      {!p ? <div className="empty">{petty.isError ? (petty.error as Error).message : "Loading..."}</div> : (
        <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr)", alignItems: "start" }}>
          <PettyCashPanel p={p} />
          {today && mayRecord ? (
            <div className="panel">
              <div className="hd"><h3>Spend from petty cash</h3></div>
              <div style={{ padding: "4px 20px 18px", display: "grid", gap: 12 }}>
                <Field label="Category" error={err?.field === "category" ? err.message : null}>
                  <select className="inp" value={f.category} onChange={(e) => setF({ ...f, category: e.target.value })}>
                    <option value="">Choose</option>{(p.categories ?? []).map((c) => <option key={c}>{c}</option>)}</select></Field>
                <Field label="What was it for" error={err?.field === "description" ? err.message : null}>
                  <SuggestInput field="expense.description" className="inp" value={f.description} onChange={(v) => setF({ ...f, description: v })} placeholder="Staff lunch" /></Field>
                <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
                  <Field label="Paid to (optional)" error={err?.field === "paidTo" ? err.message : null}>
                    <SuggestInput field="expense.paidTo" className="inp" value={f.paidTo} onChange={(v) => setF({ ...f, paidTo: v })} /></Field>
                  <Field label="Bill number (optional)" error={err?.field === "reference" ? err.message : null}>
                    <input className="inp" value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>
                </div>
                <Field label="Amount" error={err?.field === "amount" ? err.message : over ? `Petty cash has ${fmt(p.closing)}. Top it up first.` : null}>
                  <input className="inp" inputMode="decimal" value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value.replace(/[^0-9.]/g, "") })} /></Field>
                <Field label="Is this for a job?"><div className="seg" style={{ display: "flex" }}>
                  <button type="button" style={{ flex: 1 }} className={!forJob ? "on" : ""} onClick={() => setForJob(false)}>No, a garage expense</button>
                  <button type="button" style={{ flex: 1 }} className={forJob ? "on" : ""} onClick={() => setForJob(true)}>Yes, for a job</button></div></Field>
                {forJob ? <>
                  <Field label="Job" error={err?.field === "jobId" ? err.message : null}><select className="inp" value={jobId} onChange={(e) => setJobId(e.target.value)}>
                    <option value="">{openJobs.isLoading ? "Loading jobs..." : "Choose the vehicle"}</option>
                    {openJobs.data?.items.map((j) => <option key={j.id} value={j.id}>{j.province} {j.plateNo}, {j.jobNo}, {j.customer}</option>)}</select></Field>
                  <Field label="Who pays for it" error={err?.field === "charge" ? err.message : null}><div className="radios" role="radiogroup">
                    {([["CostOnly", "Job cost only", "Not on any bill. Counted as a cost of this job"],
                      ["ChargeCustomer", "Charge the customer", "Added to the customer bill at the price below"],
                      ["FreeService", "Free service", "Shown on the bill at the normal price, then taken off as a discount"]] as [JobCharge, string, string][]).map(([v, l, t]) => (
                      <label key={v} className={`radio ${charge === v ? "on" : ""}`}><input type="radio" name="pcharge" checked={charge === v} onChange={() => setCharge(v)} /><span><b>{l}</b><em>{t}</em></span></label>))}
                  </div></Field>
                  {charge !== "CostOnly" ? <Field label={charge === "FreeService" ? "Normal price of the service" : "Price on the customer bill"} error={err?.field === "billPrice" ? err.message : null}>
                    <input className="inp" inputMode="decimal" value={billPrice} placeholder={f.amount ? `${f.amount}, the cost` : "Same as the amount paid"} onChange={(e) => setBillPrice(e.target.value.replace(/[^0-9.]/g, ""))} /></Field> : null}
                </> : null}
                {err && !["category", "description", "paidTo", "reference", "amount", "jobId", "charge", "billPrice"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
                <button className="btn pri" disabled={spend.isPending || !f.category || !f.description.trim() || !(Number(f.amount) > 0) || over || (forJob && !jobId)}
                  onClick={() => spend.mutate()}><HandCoins size={17} />Record {f.amount ? fmt(Number(f.amount)) : ""} from petty cash</button>
              </div>
            </div>) : null}
        </div>)}
    </div>
  );
}
