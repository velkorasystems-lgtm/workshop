import { Fragment, useEffect, useMemo, useRef, useState } from "react";
import { AccountSelect, cardLabel, useBanks } from "../Banks";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate, useParams } from "react-router-dom";
import { Camera, Check, CircleCheck, Copy, Info, ReceiptText, ShieldCheck, Store, Truck, Printer, Upload } from "lucide-react";
import { api, ApiError } from "../api";
import type { BillRow, JobPurchasing, PartRow, PartStage, PayMethod, PaymentTerms, PurchasingOverview, SalvageReportRow, SalvageReportsView, SupplierRow } from "../types";
import { Chip, Crumbs, Field, Modal, Plate, can, fmt, fmt2, fmtDate, isTop, toast, todayIso, useMe } from "../ui";
import { JobBar } from "../JobBar";
import { CameraCapture, uploadDocument } from "./Documents";

export function PurchasingPage() {
  const me = useMe();
  const nav = useNavigate();
  const data = useQuery({ queryKey: ["purchasing"], queryFn: () => api.get<PurchasingOverview>("/api/purchasing") });
  const [paying, setPaying] = useState<BillRow | null>(null);
  const o = data.data;
  return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Purchasing"]]} /><h1>Purchasing</h1>
        <p>Parts to buy for open jobs, bills on credit and what is owed to each shop.</p></div></div>
      {data.isLoading ? <div className="loading">Loading...</div> : null}
      {o ? (
        <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 380px", alignItems: "start" }}>
          <div style={{ display: "grid", gap: 16 }}>
            <div className="panel">
              <div className="hd"><h3>Jobs with parts</h3><div className="r">{o.jobs.reduce((a, j) => a + j.waiting, 0)} parts to buy</div></div>
              {o.jobs.length === 0 ? <div className="empty">No open jobs with spare parts.</div> : (
                <div className="tw"><table className="t">
                  <thead><tr><th>Job no.</th><th>Vehicle</th><th>Insurer</th><th>Parts</th><th className="r">Approved</th><th className="r">Our cost</th></tr></thead>
                  <tbody>{o.jobs.map((j) => (
                    <tr key={j.jobId} className="click" onClick={() => nav(`/purchasing/${j.jobId}`)}>
                      <td><b>{j.jobNo}</b></td>
                      <td><Plate province={j.province} no={j.plateNo} /><div className="muted" style={{ fontSize: 12.3, marginTop: 3 }}>{j.vehicle}</div></td>
                      <td>{j.insurer ?? "Personal"}</td>
                      <td style={{ whiteSpace: "nowrap" }}>{j.waiting ? <Chip kind="a">{j.waiting} to buy</Chip> : j.allocated === j.parts ? <Chip kind="g">Allocated to the job</Chip>
                        : j.received === j.parts ? <Chip kind="b">At stores, to allocate</Chip> : <Chip kind="b">Bought, waiting for GRN</Chip>} <span className="muted sm">of {j.parts}</span></td>
                      <td className="r">{j.approved ? fmt(j.approved) : <span className="muted">With assessor</span>}</td><td className="r"><b>{j.cost ? fmt(j.cost) : ""}</b></td>
                    </tr>
                  ))}</tbody>
                </table></div>
              )}
            </div>
            <Shops />
          </div>
          <div style={{ display: "grid", gap: 16 }}>
            <BillsPanel title="Credit bills to pay" bills={o.creditBills} onPay={can(me, "SupplierPay") ? setPaying : undefined} showJob />
            <div className="panel">
              <div className="hd"><Truck size={18} /><h3>Shop balances</h3></div>
              {o.balances.length === 0 ? <div className="empty">Nothing owed to shops.</div> : o.balances.map((s) => (
                <div key={s.id} className="lrow"><span>{s.name}</span><b>{fmt(s.balance)}</b></div>
              ))}
            </div>
          </div>
        </div>
      ) : null}
      {paying ? <PayBill bill={paying} onClose={() => setPaying(null)} /> : null}
    </>
  );
}

function BillsPanel({ title, bills, onPay, onCancel, showJob }: { title: string; bills: BillRow[]; onPay?: (b: BillRow) => void; onCancel?: (b: BillRow) => void; showJob?: boolean }) {
  return (
    <div className="panel">
      <div className="hd"><ReceiptText size={18} /><h3>{title}</h3><div className="r">{bills.length}</div></div>
      {bills.length === 0 ? <div className="empty">No bills.</div> : bills.map((b) => (
        <div key={b.id} className="lrow">
          <div style={{ flex: 1, minWidth: 0 }}>
            <b>{b.supplier}, {b.billNo}</b>{b.cancelled ? <> <Chip kind="r">Cancelled</Chip></> : null}
            <div className="muted sm">{showJob ? <Link to={`/purchasing/${b.jobId}`}>{b.jobNo}{b.plateNo ? `, ${b.plateNo}` : ""}</Link> : null}{showJob ? ", " : ""}
              {b.parts} {b.parts === 1 ? "part" : "parts"}, {b.terms === "Cash" ? "cash" : b.dueDate ? `due ${fmtDate(b.dueDate)}` : "credit"}</div>
          </div>
          <div style={{ textAlign: "right" }}>
            <b>{fmt(b.cancelled ? b.total : b.balance || b.total)}</b>
            <div className="muted sm">{b.cancelled ? "" : b.balance === 0 ? "Paid" : b.paid > 0 ? `of ${fmt(b.total)}` : "Not paid"}</div>
            <div className="row" style={{ gap: 6, justifyContent: "flex-end", marginTop: 4 }}>
              {onPay && b.balance > 0 ? <button className="btn sm pri" onClick={() => onPay(b)}>Pay</button> : null}
              {onCancel && !b.cancelled ? <button className="btn sm danger" onClick={() => onCancel(b)}>Cancel bill</button> : null}
            </div>
          </div>
        </div>
      ))}
    </div>
  );
}

function PayBill({ bill, onClose }: { bill: BillRow; onClose: () => void }) {
  const qc = useQueryClient();
  const banks = useBanks();
  const [amount, setAmount] = useState(String(bill.balance));
  const [paidOn, setPaidOn] = useState(todayIso());
  const [method, setMethod] = useState<PayMethod>(bill.customerParts ? "SetOff" : "Bank");
  const [reference, setReference] = useState("");
  const [account, setAccount] = useState("");
  const [card, setCard] = useState("");
  const [chequeNo, setChequeNo] = useState("");
  const [chequeDate, setChequeDate] = useState(todayIso());
  const [err, setErr] = useState<ApiError | null>(null);
  const methods: PayMethod[] = bill.customerParts ? ["SetOff", "Cash", "Bank"] : ["Cash", "Bank", ...(banks.cards.length ? ["Card" as PayMethod] : []), "Cheque"];
  const pay = useMutation({
    mutationFn: () => api.post(`/api/bills/${bill.id}/pay`, {
      version: bill.version, amount: Number(amount), paidOn, method, reference,
      bankAccountId: (method === "Bank" || method === "Cheque") && account ? Number(account) : null,
      cardId: method === "Card" ? Number(card || banks.cards[0]?.id) : null,
      chequeNo: method === "Cheque" ? chequeNo : null, chequeDate: method === "Cheque" ? chequeDate : null,
    }),
    onSuccess: () => {
      ["purchasing", "job-purchasing", "banks", "cheques-written", "cash-flow", "outstanding"].forEach((k) => qc.invalidateQueries({ queryKey: [k] }));
      toast("g", method === "Cheque" ? `Cheque ${chequeNo.toUpperCase()} for ${fmt(Number(amount))} written to ${bill.supplier}.` : `Paid ${fmt(Number(amount))} to ${bill.supplier}.`); onClose();
    },
    onError: (e) => setErr(e as ApiError),
  });
  const label = (m: PayMethod) => m === "Bank" ? "Bank transfer" : m === "SetOff" ? "Off his bill" : m;
  return (
    <Modal title={`Pay ${bill.supplier}, bill ${bill.billNo}`} onClose={onClose} width={480}>
      <div style={{ display: "grid", gap: 12 }}>
        <div className="note b">Owed on this bill: <b>{fmt2(bill.balance)}</b> of {fmt2(bill.total)}. A bill can't be paid more than what is owed.</div>
        <Field label="Amount" error={err?.field === "amount" ? err.message : null}><input className="inp" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
        <Field label="Paid on" error={err?.field === "paidOn" ? err.message : null}><input className="inp" type="date" max={todayIso()} value={paidOn} onChange={(e) => setPaidOn(e.target.value)} /></Field>
        <Field label="How"><div className="seg" style={{ display: "flex" }}>{methods.map((m) => <button key={m} style={{ flex: 1 }} className={method === m ? "on" : ""} onClick={() => { setMethod(m); setErr(null); }}>{label(m)}</button>)}</div></Field>
        {method === "SetOff" ? <div className="note b">What the garage gives the customer for his own part is taken off what he owes on his bill for this job. No money changes hands; his bill shows it as paid by set off.</div> : null}
        {method === "Bank" || method === "Cheque" ? <AccountSelect value={account} onChange={setAccount} label={method === "Cheque" ? "Cheque book of" : "From which account"} /> : null}
        {method === "Card" ? <Field label="Card" error={err?.field === "cardId" ? err.message : null}><select className="inp" value={card} onChange={(e) => setCard(e.target.value)}>
          {banks.cards.map((c) => <option key={c.id} value={c.id}>{cardLabel(c)}</option>)}</select></Field> : null}
        {method === "Card" && banks.cards.find((c) => String(c.id) === (card || String(banks.cards[0]?.id)))?.kind === "Credit"
          ? <div className="muted sm">Owed on the credit card until its bill is paid from the bank, using Move money in Cash flow.</div> : null}
        {method === "Cheque" ? <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 10 }}>
          <Field label="Cheque number" error={err?.field === "chequeNo" ? err.message : null}><input className="inp" value={chequeNo} onChange={(e) => setChequeNo(e.target.value)} /></Field>
          <Field label="Date on the cheque" error={err?.field === "chequeDate" ? err.message : null}><input className="inp" type="date" value={chequeDate} onChange={(e) => setChequeDate(e.target.value)} /></Field>
        </div> : null}
        {method === "Cheque" ? <div className="muted sm">The bank balance changes when the cheque clears. Mark it cleared in Cash flow.</div> : null}
        {method === "Cash" || method === "Bank" || method === "Card" ? <Field label="Reference"><input className="inp" value={reference} onChange={(e) => setReference(e.target.value)} /></Field> : null}
        {err && !["amount", "paidOn", "chequeNo", "chequeDate", "cardId"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={pay.isPending || !Number(amount) || (method === "Cheque" && !chequeNo.trim())} onClick={() => pay.mutate()}>Pay {amount ? fmt(Number(amount)) : ""}</button></div>
      </div>
    </Modal>
  );
}

function Shops() {
  const me = useMe();
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ["suppliers"], queryFn: () => api.get<SupplierRow[]>("/api/suppliers") });
  const [form, setForm] = useState({ name: "", phone: "", creditDays: "30" });
  const [openShop, setOpenShop] = useState<number | null>(null);
  const bills = useQuery({ queryKey: ["supplier-bills", openShop], queryFn: () => api.get<BillRow[]>(`/api/suppliers/${openShop}/bills`), enabled: openShop != null });
  const add = useMutation({
    mutationFn: () => api.post("/api/suppliers", { name: form.name, phone: form.phone, address: "", creditDays: Number(form.creditDays || 0), isActive: true }),
    onSuccess: () => { setForm({ name: "", phone: "", creditDays: "30" }); qc.invalidateQueries({ queryKey: ["suppliers"] }); toast("g", "Shop added."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  return (
    <div className="panel">
      <div className="hd"><Store size={18} /><h3>Shops</h3><div className="r">{list.data?.filter((s) => s.isActive).length ?? 0}</div></div>
      <div className="tw"><table className="t"><thead><tr><th>Shop</th><th>Phone</th><th>Credit</th><th className="r">Owed</th></tr></thead><tbody>
        {list.data?.map((s) => (
          <Fragment key={s.id}>
            <tr className="click" onClick={() => setOpenShop(openShop === s.id ? null : s.id)} aria-expanded={openShop === s.id}>
              <td><b>{s.name}</b>{s.isActive ? null : <> <Chip kind="n">Not used</Chip></>}<div className="muted sm">{openShop === s.id ? "Hide bills" : "Show bills"}</div></td>
              <td className="muted">{s.phone}</td><td>{s.creditDays} days</td><td className="r">{s.balance ? fmt(s.balance) : ""}</td></tr>
            {openShop === s.id ? <tr><td colSpan={4} style={{ padding: 0, background: "var(--line2)" }}>
              {bills.isLoading ? <div className="loading">Loading...</div> : (bills.data ?? []).length === 0 ? <div className="empty">No bills from this shop yet.</div> : (
                <table className="t compact"><tbody>{bills.data!.map((b) => (
                  <tr key={b.id}><td><b>{b.billNo}</b><div className="muted sm">{b.jobId ? <Link to={`/purchasing/${b.jobId}`}>{b.jobNo}, {b.plateNo}</Link> : "Stores"}</div></td>
                    <td className="muted">{fmtDate(b.billDate)}</td><td>{b.cancelled ? <Chip kind="r">Cancelled</Chip> : b.balance === 0 ? <Chip kind="g">Paid</Chip> : <Chip kind="a">Owed {fmt(b.balance)}</Chip>}</td>
                    <td className="r"><b>{fmt(b.total)}</b></td></tr>))}</tbody></table>)}
            </td></tr> : null}
          </Fragment>
        ))}
      </tbody></table></div>
      {can(me, "SuppliersManage") ? (
        <form className="row" style={{ padding: 14, flexWrap: "wrap", borderTop: "1px solid var(--line)" }} onSubmit={(e) => { e.preventDefault(); add.mutate(); }}>
          <input className="inp" style={{ flex: 2, minWidth: 160 }} placeholder="Shop name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
          <input className="inp" style={{ flex: 1, minWidth: 120 }} placeholder="Phone" value={form.phone} onChange={(e) => setForm({ ...form, phone: e.target.value })} />
          <label className="row" style={{ gap: 6 }}><input className="inp" style={{ width: 70 }} inputMode="numeric" aria-label="Credit days" value={form.creditDays} onChange={(e) => setForm({ ...form, creditDays: e.target.value.replace(/\D/g, "") })} /><span className="muted">days credit</span></label>
          <button className="btn pri" disabled={!form.name.trim() || add.isPending}>Add shop</button>
        </form>
      ) : null}
    </div>
  );
}

type Draft = { priceCheckedFrom: string; supplierId: string; billNo: string; terms: PaymentTerms; cost: string; sell: string; ownPart: boolean };

/** With id the page sits inside the job page, without its own header. */
export function JobPurchasingPage({ id }: { id?: number } = {}) {
  const params = useParams();
  const jobId = id != null ? String(id) : params.jobId;
  const embedded = id != null;
  const me = useMe();
  const nav = useNavigate();
  const qc = useQueryClient();
  const edit = can(me, "PurchasingEdit");
  const data = useQuery({ queryKey: ["job-purchasing", jobId], queryFn: () => api.get<JobPurchasing>(`/api/jobs/${jobId}/purchasing`) });
  const suppliers = useQuery({ queryKey: ["suppliers"], queryFn: () => api.get<SupplierRow[]>("/api/suppliers") });
  const [drafts, setDrafts] = useState<Record<number, Draft>>({});
  const [quotes, setQuotes] = useState<Record<string, string>>({});
  const [cols, setCols] = useState<number[]>([]);
  const [err, setErr] = useState<ApiError | null>(null);
  const [newShop, setNewShop] = useState<{ name: string; phone: string } | null>(null);
  const addShop = useMutation({
    mutationFn: () => api.post<{ id: number }>("/api/suppliers", { name: newShop!.name, phone: newShop!.phone, address: "", creditDays: 0, isActive: true }),
    onSuccess: (r) => { setCols((c) => [...c, r.id]); setNewShop(null); qc.invalidateQueries({ queryKey: ["suppliers"] }); toast("g", "Shop added. Type its prices."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const [paying, setPaying] = useState<BillRow | null>(null);
  const [cancelling, setCancelling] = useState<BillRow | null>(null);
  const d = data.data;

  useEffect(() => {
    if (!d) return;
    setDrafts(Object.fromEntries(d.parts.map((p) => [p.lineId, { priceCheckedFrom: p.priceCheckedFrom, supplierId: p.bought ? String(p.bought.supplierId) : "", billNo: p.bought?.billNo ?? "", terms: p.bought?.terms ?? "Credit", cost: p.bought ? String(p.bought.cost) : "",
      sell: p.sellingPrice != null ? String(p.sellingPrice) : p.agreed != null ? String(p.agreed) : "", ownPart: p.customerOwn }])));
    setQuotes(Object.fromEntries(d.parts.flatMap((p) => Object.entries(p.quotes).map(([s, v]) => [`${p.lineId}:${s}`, String(v)]))));
    setCols((c) => [...new Set([...d.quoteSuppliers.map((s) => s.id), ...c])]);
  }, [d]);

  const refresh = (next: JobPurchasing) => { qc.setQueryData(["job-purchasing", jobId], next); qc.invalidateQueries({ queryKey: ["purchasing"] }); qc.invalidateQueries({ queryKey: ["activity"] }); };
  const saveQuotes = useMutation({
    mutationFn: () => api.put<JobPurchasing>(`/api/jobs/${jobId}/quotes`, {
      quotes: d!.parts.flatMap((p) => cols.map((s) => { const v = quotes[`${p.lineId}:${s}`]; return { lineId: p.lineId, supplierId: s, price: v ? Number(v) : null }; })),
    }),
    onSuccess: (n) => { refresh(n); toast("g", "Prices from shops saved."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const save = useMutation({
    mutationFn: () => api.put<JobPurchasing>(`/api/jobs/${jobId}/purchases`, {
      billDate: null,
      rows: d!.parts.map((p) => {
        const x = drafts[p.lineId];
        const buy = { lineId: p.lineId, priceCheckedFrom: x.priceCheckedFrom, supplierId: x.supplierId ? Number(x.supplierId) : null, billNo: x.billNo || null, terms: x.terms, cost: x.cost ? Number(x.cost) : null };
        if (!p.customer) return buy;
        return x.ownPart ? { ...buy, supplierId: null, billNo: null, cost: null, customerOwn: true } : { ...buy, sellingPrice: x.sell !== "" ? Number(x.sell) : null, customerOwn: false };
      }),
    }),
    onSuccess: (n) => { setErr(null); refresh(n); toast("g", "Purchases saved."); },
    onError: (e) => setErr(e as ApiError),
  });
  // Parts ticked for a purchase order: one order is made for each shop chosen on those rows, at the price typed in.
  const [poPick, setPoPick] = useState<Record<number, boolean>>({});
  const makePo = useMutation({
    mutationFn: async () => {
      const picked = d!.parts.filter((p) => poPick[p.lineId]);
      const noShop = picked.find((p) => !drafts[p.lineId]?.supplierId);
      if (noShop) throw new Error(`Choose the shop for ${noShop.description} first.`);
      const byShop = new Map<string, PartRow[]>();
      for (const p of picked) byShop.set(drafts[p.lineId].supplierId, [...(byShop.get(drafts[p.lineId].supplierId) ?? []), p]);
      let last: JobPurchasing | null = null;
      for (const [shop, rows] of byShop)
        last = await api.post<JobPurchasing>(`/api/jobs/${jobId}/purchase-orders`, {
          supplierId: Number(shop), date: null, notes: "",
          lines: rows.map((p) => ({ lineId: p.lineId, quantity: 1, price: Number(drafts[p.lineId].cost || p.target || p.approved || 0) })),
        });
      return { last: last!, count: byShop.size };
    },
    onSuccess: ({ last, count }) => {
      refresh(last); setPoPick({});
      const o = last.orders[last.orders.length - 1];
      toast("g", count === 1 ? `Purchase order ${o.orderNo} made.` : `${count} purchase orders made.`);
      if (count === 1) nav(`/print/purchase-order/${o.id}`);
    },
    onError: (e) => toast("r", (e as Error).message),
  });
  const cancelPo = useMutation({
    mutationFn: (id: number) => api.post<JobPurchasing>(`/api/purchase-orders/${id}/cancel`),
    onSuccess: (n) => { refresh(n); toast("g", "Purchase order cancelled."); },
    onError: (e) => toast("r", (e as Error).message),
  });

  const names = useMemo(() => Object.fromEntries((suppliers.data ?? []).map((s) => [s.id, s.name])), [suppliers.data]);
  if (data.isLoading) return <div className="loading">Loading...</div>;
  if (!d) return <div className="note r">{(data.error as Error)?.message ?? "Not found."}</div>;
  const set = (id: number, patch: Partial<Draft>) => setDrafts({ ...drafts, [id]: { ...drafts[id], ...patch } });
  const active = (suppliers.data ?? []).filter((s) => s.isActive);
  // A part the customer brings himself: bought from him at the price agreed with him, while the insurer pays the approved price.
  const own = (id: string) => !!id && !!active.find((s) => String(s.id) === id)?.isCustomerParts;
  const best = (p: PartRow) => { const vals = cols.map((s) => Number(quotes[`${p.lineId}:${s}`] || 0)).filter((v) => v > 0); return vals.length ? Math.min(...vals) : null; };
  const quoteTotal = d.parts.reduce((a, p) => a + (best(p) ?? 0), 0);
  const draftCost = (p: PartRow) => (p.bought ? p.bought.cost : Number(drafts[p.lineId]?.cost || 0) || null);
  const marginOf = (p: PartRow) => { const c = draftCost(p); return c != null && p.approved ? Math.round((1000 * (p.approved - c)) / p.approved) / 10 : null; };
  const marginKind = (m: number | null) => (m == null ? "n" : m < 0 ? "r" : m >= d.targetMarginPercent ? "g" : "a");
  const dirtyBuys = d.parts.some((p) => !p.bought && (drafts[p.lineId]?.supplierId || drafts[p.lineId]?.cost || drafts[p.lineId]?.billNo))
    || d.parts.some((p) => drafts[p.lineId] && drafts[p.lineId].priceCheckedFrom !== p.priceCheckedFrom)
    || d.parts.some((p) => p.customer && drafts[p.lineId] && (drafts[p.lineId].ownPart !== p.customerOwn
      || (!drafts[p.lineId].ownPart && drafts[p.lineId].sell !== (p.sellingPrice != null ? String(p.sellingPrice) : p.agreed != null ? String(p.agreed) : ""))
      || (!drafts[p.lineId].ownPart && p.sellingPrice == null && drafts[p.lineId].sell !== "")));
  const claimParts = d.parts.filter((p) => !p.customer);
  const customerParts = d.parts.filter((p) => p.customer);

  const steps = <div className="steps-inline">{d.steps.map((s, i) => (
    <span key={s.name} className={s.state}>{s.state === "done" ? <span className="n"><Check size={13} strokeWidth={3} /></span> : <span className="n">{i + 1}</span>}{s.name}{s.state === "skipped" && s.label ? <em>{s.label}</em> : null}</span>
  ))}</div>;
  const acts = (
        <div className="acts">
          {embedded ? null : <Link className="btn" to={`/jobs/${d.jobId}`}>Job card</Link>}
          {d.quotations.length ? <Link className="btn" to={`/print/parts-quotation/${d.jobId}?no=${d.quotations[d.quotations.length - 1].no}`}><Printer size={17} />Quotation {d.quotations[d.quotations.length - 1].quoteNo ?? d.quotations[d.quotations.length - 1].no}</Link> : null}
          {edit ? <button className="btn pri" disabled={save.isPending || !dirtyBuys} onClick={() => save.mutate()}><Check size={17} />Save purchases</button> : null}
        </div>);

  return (
    <>
      {embedded ? <div className="subbar">{steps}{acts}</div> : <>
      <JobBar jobId={jobId} />
      <div className="ph">
        <div>
          <Crumbs items={[["Purchasing", "/purchasing"], [`${d.jobNo}-SP`]]} />
          <div className="row" style={{ gap: 12, flexWrap: "wrap" }}><h1>Buying parts for {d.vehicle}</h1><Plate province={d.province} no={d.plateNo} size="lg" />
            {d.insurer ? <Chip kind="n">{d.insurer}</Chip> : null}</div>
          {steps}
        </div>
        {acts}
      </div></>}

      {d.parts.length === 0 ? <div className="panel empty">No spare parts on this job's estimates yet.</div> : <>
        <div className="panel">
          <div className="hd"><h3>Prices from shops</h3><span className="muted sm">To work out the garage's quotation</span><div className="r">
            {edit ? <select className="cell-in" style={{ width: 210 }} value="" aria-label="Add a shop column" onChange={(e) => {
              if (e.target.value === "new") setNewShop({ name: "", phone: "" }); else if (e.target.value) setCols([...cols, Number(e.target.value)]); }}>
              <option value="">{cols.length ? "Add another shop" : "Add a shop you asked"}</option>
              {active.filter((s) => !cols.includes(s.id)).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
              <option value="new">New shop...</option></select> : null}
            {edit && cols.length ? <button className="btn sm" disabled={saveQuotes.isPending} onClick={() => saveQuotes.mutate()}>Save prices</button> : null}</div></div>
          {newShop ? (
            <div className="row" style={{ gap: 8, padding: "0 20px 14px", flexWrap: "wrap" }}>
              <input className="inp" style={{ flex: 2, minWidth: 180 }} placeholder="Shop name" autoFocus value={newShop.name} onChange={(e) => setNewShop({ ...newShop, name: e.target.value })} />
              <input className="inp" style={{ flex: 1, minWidth: 130 }} placeholder="Phone" value={newShop.phone} onChange={(e) => setNewShop({ ...newShop, phone: e.target.value })} />
              <button className="btn pri" disabled={!newShop.name.trim() || addShop.isPending} onClick={() => addShop.mutate()}>Add shop</button>
              <button className="btn" onClick={() => setNewShop(null)}>Cancel</button>
            </div>
          ) : null}
          {cols.length === 0 ? <div className="empty">{edit ? "Add the shops you asked, then type their prices." : "No shop prices yet."}{active.length === 0 ? " Add shops on the Purchasing page first." : ""}</div> : (
            <div className="tw"><table className="t">
              <thead><tr><th>Part</th>{cols.map((s) => <th key={s} className="r">{names[s] ?? d.quoteSuppliers.find((x) => x.id === s)?.name}</th>)}</tr></thead>
              <tbody>
                {d.parts.filter((p) => p.stage !== "WaitingDr").map((p) => {
                  const b = best(p);
                  return (
                    <tr key={p.lineId}><td><b>{p.description}</b> <span className="muted sm">{p.estimate} line {p.lineNo}</span></td>
                      {cols.map((s) => {
                        const k = `${p.lineId}:${s}`; const v = quotes[k] ?? ""; const isBest = b != null && Number(v) === b;
                        return <td key={s} className="r">{edit ? <input className={`cell-in num ${isBest ? "best" : ""}`} style={{ width: 110 }} inputMode="decimal" aria-label={`${p.description} price`} value={v}
                          onChange={(e) => setQuotes({ ...quotes, [k]: e.target.value.replace(/[^0-9.]/g, "") })} /> : isBest ? <Chip kind="g"><CircleCheck size={14} />{fmt(Number(v))}</Chip> : v ? fmt(Number(v)) : ""}</td>;
                      })}
                    </tr>
                  );
                })}
                <tr className="hl"><td><b>Lowest price for each part</b></td><td colSpan={cols.length} className="r"><b>{fmt(quoteTotal)}</b></td></tr>
              </tbody>
            </table></div>
          )}
        </div>

        <QuotationPanel d={d} edit={edit} shopPrices={(p) => cols.map((sid) => ({ shop: names[sid] ?? d.quoteSuppliers.find((x) => x.id === sid)?.name ?? "", price: Number(quotes[`${p.lineId}:${sid}`] || 0) })).filter((x) => x.price > 0)} onSaved={refresh} />
        {can(me, "RevisionsEdit") ? <AssessorPricesPanel d={d} onSaved={refresh} /> : null}

        <DrPanel d={d} />
        <SalvageReports jobId={d.jobId} />

        {customerParts.length ? <CustomerParts d={d} parts={customerParts} drafts={drafts} set={set} edit={edit} active={active} quotes={quotes} err={err} /> : null}

        {claimParts.length ? <div className="panel">
          <div className="hd"><h3>Approved prices and what we paid</h3><div className="r">Target margin {d.targetMarginPercent}%
            {can(me, "SettingsManage") ? <Link className="btn sm" to="/settings">Change</Link> : null}</div></div>
          <div className="tw"><table className="t compact">
            <thead><tr><th>Part</th><th>Basis</th><th className="r">Allowed</th><th>Assessor's shop</th><th className="r">Target buy</th><th>Bought from</th><th>PO</th><th>Bill no.</th><th>Payment</th><th className="r">Our cost</th><th className="r">Margin</th></tr></thead>
            <tbody>
              {claimParts.filter((p) => p.stage !== "WaitingDr").map((p) => {
                const x = drafts[p.lineId]; if (!x) return null;
                const m = p.bought ? p.marginPercent : marginOf(p);
                const over = p.approved != null && (draftCost(p) ?? 0) > p.approved;
                const locked = !!p.bought || !edit;
                return (
                  <tr key={p.lineId} className={over ? "warnrow" : ""}>
                    <td><b>{p.description}</b>{p.report ? <> <span className="cd c-a" title={p.report === "DR" ? "Dismantle and report" : "Test run report"}>{p.report}</span></> : null}</td>
                    <td>{p.basis !== "None" ? <span className="cd c-b">{p.basis}</span> : null}</td>
                    <td className="r"><b>{p.approved != null ? fmt(p.approved) : <span className="muted">{STAGE[p.stage]}</span>}</b></td>
                    <td>{p.assessorShop ? <>{p.assessorShop}{p.assessorShopPhone ? <div className="muted sm">{p.assessorShopPhone}</div> : null}</>
                      : locked ? <span className="muted">{x.priceCheckedFrom}</span>
                      : <input className="cell-in" style={{ width: 130 }} value={x.priceCheckedFrom} placeholder="Shop he named" aria-label="Shop the assessor named" onChange={(e) => set(p.lineId, { priceCheckedFrom: e.target.value })} />}</td>
                    <td className="r muted">{p.target != null ? fmt(p.target) : ""}</td>
                    <td>{locked ? (p.bought ? <>{p.bought.supplier}<div className="muted sm">{p.bought.allocatedAt ? "Allocated to the job" : p.bought.receivedAt ? "At stores, to allocate" : "Waiting for stores GRN"}</div></> : "") : <select className="cell-in" style={{ width: 130 }} value={x.supplierId} aria-label="Bought from" onChange={(e) => { const q = quotes[`${p.lineId}:${e.target.value}`]; set(p.lineId, { supplierId: e.target.value, ...(q && !x.cost ? { cost: q } : {}) }); }}>
                      <option value="">Choose</option>{active.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select>}</td>
                    <td>{p.orderNo ? <Link className="cd c-b" to={`/print/purchase-order/${d.orders.find((o) => o.orderNo === p.orderNo && !o.cancelled)?.id}`}>{p.orderNo.split("/").pop()}</Link>
                      : !locked && p.stage === "Allowed" ? <input type="checkbox" checked={!!poPick[p.lineId]} aria-label={`Purchase order for ${p.description}`} onChange={(e) => setPoPick({ ...poPick, [p.lineId]: e.target.checked })} /> : null}</td>
                    <td>{locked ? (p.bought?.billNo ?? "") : own(x.supplierId) ? <span className="muted sm">none</span> : <input className={`cell-in ${err?.field === "billNo" && err.message.includes(x.billNo) && x.billNo ? "bad" : ""}`} style={{ width: 86 }} value={x.billNo} aria-label="Bill number" onChange={(e) => set(p.lineId, { billNo: e.target.value })} />}</td>
                    <td>{locked ? (p.bought ? <Chip kind={p.bought.terms === "Credit" ? "b" : "n"}>{p.bought.terms}</Chip> : null)
                      : own(x.supplierId) ? <span className="muted sm" title="Owed to the customer, paid to him or taken off his bill">owed to him</span>
                      : <div className="seg tight">{(["Credit", "Cash"] as PaymentTerms[]).map((t) => <button key={t} className={x.terms === t ? "on" : ""} onClick={() => set(p.lineId, { terms: t })}>{t}</button>)}</div>}</td>
                    <td className="r">{locked ? <b>{p.bought ? fmt(p.bought.cost) : ""}</b> : <input className="cell-in num" style={{ width: 90 }} inputMode="decimal" aria-label="Our cost" value={x.cost} onChange={(e) => set(p.lineId, { cost: e.target.value.replace(/[^0-9.]/g, "") })} />}</td>
                    <td className="r">{m != null ? <Chip kind={marginKind(m)}>{m.toFixed(1)}%</Chip> : null}</td>
                  </tr>
                );
              })}
              <tr className="hl"><td colSpan={2}><b>Total</b></td><td className="r"><b>{fmt(claimParts.reduce((a, p) => a + (p.approved ?? 0), 0))}</b></td><td /><td className="r muted">{fmt(d.targetTotal)}</td><td colSpan={4} />
                <td className="r"><b>{fmt(claimParts.reduce((a, p) => a + (draftCost(p) ?? 0), 0)) || ""}</b></td><td className="r">{d.marginPercent != null && customerParts.length === 0 ? <Chip kind={marginKind(d.marginPercent)}>{d.marginPercent.toFixed(1)}%</Chip> : null}</td></tr>
            </tbody>
          </table></div>
          {err ? <div className="note r" style={{ margin: 16 }}><Copy size={18} /><div>{err.message}</div></div> : null}
          {edit && Object.values(poPick).some(Boolean) ? (
            <div className="row" style={{ padding: "12px 20px", borderTop: "1px solid var(--line)", gap: 10, flexWrap: "wrap" }}>
              <span className="muted">Some shops ask for a purchase order first. Tick the parts, choose the shop and price on each, then make the order.</span>
              <span style={{ flex: 1 }} />
              <button className="btn pri" disabled={makePo.isPending} onClick={() => makePo.mutate()}><Printer size={16} />Make purchase order</button>
            </div>
          ) : null}
          {d.orders.length ? <div style={{ borderTop: "1px solid var(--line)" }}>{d.orders.map((o) => (
            <div key={o.id} className="lrow">
              <span><b>{o.orderNo}</b> <span className="muted">{o.supplier}, {fmtDate(o.date)}, {o.lines.length === 1 ? "1 part" : `${o.lines.length} parts`}</span>{o.cancelled ? <> <Chip kind="r">Cancelled</Chip></> : null}</span>
              <span className="row" style={{ gap: 8 }}><b>{fmt(o.total)}</b><Link className="btn sm" to={`/print/purchase-order/${o.id}`}><Printer size={15} />Print</Link>
                {edit && !o.cancelled ? <button className="btn sm danger" onClick={() => cancelPo.mutate(o.id)}>Cancel</button> : null}</span>
            </div>))}</div> : null}
        </div> : null}
        {customerParts.length && !claimParts.length && err ? <div className="note r"><Copy size={18} /><div>{err.message}</div></div> : null}

        <div className="grid" style={{ gridTemplateColumns: "repeat(3, minmax(0,1fr))", alignItems: "start" }}>
          <BillsPanel title="Bills on this job" bills={d.bills} onPay={can(me, "SupplierPay") ? setPaying : undefined} onCancel={can(me, "BillsCancel") ? setCancelling : undefined} />
          <div className="panel">
            <div className="hd"><Truck size={18} /><h3>Shop balances</h3></div>
            {(suppliers.data ?? []).filter((s) => s.balance > 0).slice(0, 6).map((s) => <div key={s.id} className="lrow"><span>{s.name}</span><b>{fmt(s.balance)}</b></div>)}
            {(suppliers.data ?? []).every((s) => s.balance <= 0) ? <div className="empty">Nothing owed to shops.</div> : null}
          </div>
          <div className="panel" style={{ padding: "16px 20px" }}>
            <div className="row" style={{ marginBottom: 8 }}><ShieldCheck size={18} /><b>Double payment guard</b></div>
            <p className="muted" style={{ lineHeight: 1.5 }}>Every bill is stored with shop, bill number and job. A bill number can be entered only once for each shop, can be paid only up to its balance, and a part already on a bill can't be bought again.</p>
          </div>
        </div>
      </>}
      {paying ? <PayBill bill={paying} onClose={() => setPaying(null)} /> : null}
      {cancelling ? <CancelBill bill={cancelling} jobId={d.jobId} onClose={() => setCancelling(null)} /> : null}
    </>
  );
}

function CancelBill({ bill, jobId, onClose }: { bill: BillRow; jobId: number; onClose: () => void }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  const m = useMutation({
    mutationFn: () => api.post(`/api/bills/${bill.id}/cancel`, { reason }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["job-purchasing", String(jobId)] }); qc.invalidateQueries({ queryKey: ["purchasing"] }); toast("g", `Bill ${bill.billNo} cancelled.`); onClose(); },
    onError: (e) => toast("r", (e as Error).message),
  });
  return (
    <Modal title={`Cancel bill ${bill.billNo} from ${bill.supplier}`} onClose={onClose} width={460}>
      <div style={{ display: "grid", gap: 12 }}>
        <p>The bill stays on record as cancelled, its entries in the accounts are reversed, and its parts can be bought again. A bill with payments can't be cancelled.</p>
        <Field label="Reason"><input className="inp" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Wrong shop entered" /></Field>
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Keep the bill</button>
          <button className="btn danger" disabled={!reason.trim() || m.isPending} onClick={() => m.mutate()}>Cancel bill</button></div>
      </div>
    </Modal>
  );
}

/** DR and TR parts are not bought until the assessor sees them again and allows them in a later revision. */
function DrPanel({ d }: { d: JobPurchasing }) {
  const rows = d.parts.filter((p) => p.stage === "WaitingDr");
  if (!rows.length) return null;
  return (
    <div className="panel">
      <div className="hd"><h3>Waiting for the assessor to check</h3><span className="muted sm">Not to be bought yet</span></div>
      <div className="tw"><table className="t compact">
        <thead><tr><th>Part</th><th>Code</th><th>Estimate</th><th>What happens next</th></tr></thead>
        <tbody>{rows.map((p) => (
          <tr key={p.lineId}>
            <td><b>{p.description}</b></td>
            <td><span className="cd c-a">{p.code === "TestRun" ? "TR" : "DR"}</span></td>
            <td className="muted">{p.estimate}</td>
            <td className="muted">The technicians take it off and the assessor checks it. Once he decides it on the DR supplementary it comes here to be quoted and bought, marked DR.</td>
          </tr>
        ))}</tbody>
      </table></div>
    </div>
  );
}

const STAGE: Record<PartStage, string> = {
  WaitingAssessor: "Not assessed",
  ToQuote: "To quote",
  WithAssessor: "With the assessor",
  Open: "Open",
  Allowed: "Allowed",
  WaitingDr: "After DR",
  Customer: "Customer's work",
};

/**
 * Parts on work the customer pays for himself. No assessor and no quotation: the service advisor finds the part's price, the
 * customer agrees, and the garage buys it and sets what it charges him. A part he brings himself is not bought or charged,
 * only fitted.
 */
function CustomerParts({ d, parts, drafts, set, edit, active, quotes, err }: { d: JobPurchasing; parts: PartRow[]; drafts: Record<number, Draft>; set: (id: number, patch: Partial<Draft>) => void;
  edit: boolean; active: SupplierRow[]; quotes: Record<string, string>; err: ApiError | null }) {
  const shops = active.filter((s) => !s.isCustomerParts);
  const sellOf = (p: PartRow) => { const x = drafts[p.lineId]; return x?.ownPart ? 0 : Number(x?.sell || 0); };
  const costOf = (p: PartRow) => (p.bought ? p.bought.cost : Number(drafts[p.lineId]?.cost || 0));
  const total = parts.reduce((a, p) => a + sellOf(p), 0);
  const cost = parts.reduce((a, p) => a + (drafts[p.lineId]?.ownPart ? 0 : costOf(p)), 0);
  return (
    <div className="panel">
      <div className="hd"><h3>Parts for the customer's own work</h3><span className="muted sm">No assessor or quotation. Buy once the customer agrees the price.</span></div>
      <div className="tw"><table className="t compact">
        <thead><tr><th>Part</th><th className="r">Agreed</th><th>He brings it</th><th className="r">Charge him</th><th>Bought from</th><th>Bill no.</th><th>Payment</th><th className="r">Our cost</th><th className="r">Profit</th></tr></thead>
        <tbody>
          {parts.map((p) => {
            const x = drafts[p.lineId]; if (!x) return null;
            const locked = !!p.bought || !edit;
            const c = costOf(p);
            const profit = x.ownPart || !c ? null : sellOf(p) - c;
            return (
              <tr key={p.lineId} className={profit != null && profit < 0 ? "warnrow" : ""}>
                <td><b>{p.description}</b> <span className="muted sm">{p.estimate}</span></td>
                <td className="r muted">{p.agreed != null ? fmt(p.agreed) : ""}</td>
                <td>{p.bought ? <span className="muted sm">Bought</span> : <label className="row" style={{ gap: 6 }}><input type="checkbox" disabled={!edit} checked={x.ownPart}
                  aria-label={`${p.description} brought by the customer`} onChange={(e) => set(p.lineId, { ownPart: e.target.checked })} /><span className="muted sm">Fitting only</span></label>}</td>
                <td className="r">{x.ownPart ? <span className="muted">Not charged</span> : !edit ? <b>{x.sell ? fmt(Number(x.sell)) : ""}</b>
                  : <input className={`cell-in num ${err?.field === "sellingPrice" && err.message.includes(p.description) ? "bad" : ""}`} style={{ width: 96 }} inputMode="decimal" aria-label={`${p.description} price to the customer`} value={x.sell}
                    onChange={(e) => set(p.lineId, { sell: e.target.value.replace(/[^0-9.]/g, "") })} />}</td>
                <td>{x.ownPart ? null : locked ? (p.bought ? <>{p.bought.supplier}<div className="muted sm">{p.bought.allocatedAt ? "Allocated to the job" : p.bought.receivedAt ? "At stores, to allocate" : "Waiting for stores GRN"}</div></> : "")
                  : <select className="cell-in" style={{ width: 130 }} value={x.supplierId} aria-label="Bought from" onChange={(e) => { const q = quotes[`${p.lineId}:${e.target.value}`]; set(p.lineId, { supplierId: e.target.value, ...(q && !x.cost ? { cost: q } : {}) }); }}>
                    <option value="">Choose</option>{shops.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select>}</td>
                <td>{x.ownPart ? null : locked ? (p.bought?.billNo ?? "") : <input className="cell-in" style={{ width: 86 }} value={x.billNo} aria-label="Bill number" onChange={(e) => set(p.lineId, { billNo: e.target.value })} />}</td>
                <td>{x.ownPart ? null : locked ? (p.bought ? <Chip kind={p.bought.terms === "Credit" ? "b" : "n"}>{p.bought.terms}</Chip> : null)
                  : <div className="seg tight">{(["Credit", "Cash"] as PaymentTerms[]).map((t) => <button key={t} className={x.terms === t ? "on" : ""} onClick={() => set(p.lineId, { terms: t })}>{t}</button>)}</div>}</td>
                <td className="r">{x.ownPart ? null : locked ? <b>{p.bought ? fmt(p.bought.cost) : ""}</b> : <input className="cell-in num" style={{ width: 90 }} inputMode="decimal" aria-label="Our cost" value={x.cost} onChange={(e) => set(p.lineId, { cost: e.target.value.replace(/[^0-9.]/g, "") })} />}</td>
                <td className="r">{profit != null ? <Chip kind={profit < 0 ? "r" : "g"}>{fmt(profit)}</Chip> : null}</td>
              </tr>
            );
          })}
          <tr className="hl"><td colSpan={3}><b>Total</b></td><td className="r"><b>{fmt(total)}</b></td><td colSpan={3} /><td className="r"><b>{cost ? fmt(cost) : ""}</b></td>
            <td className="r">{cost ? <b>{fmt(total - cost)}</b> : null}</td></tr>
        </tbody>
      </table></div>
      <div className="muted sm" style={{ padding: "10px 20px" }}>The customer's bill charges each part at the price set here. Until a part is bought, the agreed estimate price is used. {d.bills.length ? "" : "Save purchases to record the shop bills."}</div>
    </div>
  );
}

type QuoteDraft = { on: boolean; price: string; shop: string };

/**
 * The garage's quotation for the parts the assessor marked after his first visit. The price starts on the highest shop
 * price typed in above, with that shop as the reference, and can be changed. Saved quotations can be printed again.
 */
function QuotationPanel({ d, edit, shopPrices, onSaved }: { d: JobPurchasing; edit: boolean; shopPrices: (p: PartRow) => { shop: string; price: number }[]; onSaved: (n: JobPurchasing) => void }) {
  const nav = useNavigate();
  const toQuote = d.parts.filter((p) => p.stage === "ToQuote");
  const waiting = d.parts.filter((p) => p.stage === "WaitingAssessor").length;
  const [draft, setDraft] = useState<Record<number, QuoteDraft>>({});
  const [sentOn, setSentOn] = useState(todayIso());
  const [notes, setNotes] = useState("");
  const row = (p: PartRow): QuoteDraft => {
    if (draft[p.lineId]) return draft[p.lineId];
    const top = [...shopPrices(p)].sort((a, b) => b.price - a.price)[0];
    return { on: true, price: top ? String(top.price) : "", shop: top?.shop ?? "" };
  };
  const set = (p: PartRow, patch: Partial<QuoteDraft>) => setDraft({ ...draft, [p.lineId]: { ...row(p), ...patch } });
  const picked = toQuote.filter((p) => row(p).on);
  const total = picked.reduce((a, p) => a + (Number(row(p).price) || 0), 0);
  const send = useMutation({
    mutationFn: () => api.post<JobPurchasing>(`/api/jobs/${d.jobId}/quotations`, {
      sentOn, notes, lines: picked.map((p) => ({ lineId: p.lineId, price: Number(row(p).price) || 0, referenceShop: row(p).shop })),
    }),
    onSuccess: (n) => {
      onSaved(n); setDraft({}); setNotes("");
      const no = n.quotations[n.quotations.length - 1].no;
      toast("g", `Quotation ${no} saved. Print it and send it to the assessor.`);
      nav(`/print/parts-quotation/${d.jobId}?no=${no}`);
    },
    onError: (e) => toast("r", (e as Error).message),
  });
  if (toQuote.length === 0 && d.quotations.length === 0 && waiting === 0) return null;
  return (
    <div className="panel">
      <div className="hd"><h3>Quotation to the assessor</h3>
        <span className="muted sm">He checks the prices with his shops and allows a price for each part</span></div>
      {waiting ? <div className="note a" style={{ margin: "0 20px 14px" }}><div>{waiting === 1 ? "1 part waits" : `${waiting} parts wait`} for the assessor's first visit. After that visit is locked, the parts he marks to buy come here to be quoted.</div></div> : null}
      {toQuote.length ? <>
        <div className="tw"><table className="t compact">
          <thead><tr>{edit ? <th style={{ width: 30 }} /> : null}<th>Part</th><th>Basis</th><th>Reference shop</th><th className="r">Our price</th></tr></thead>
          <tbody>
            {toQuote.map((p) => {
              const r = row(p); const prices = shopPrices(p);
              return (
                <tr key={p.lineId} className={r.on ? "" : "off"}>
                  {edit ? <td><input type="checkbox" checked={r.on} aria-label={`Put ${p.description} on the quotation`} onChange={(e) => set(p, { on: e.target.checked })} /></td> : null}
                  <td><b>{p.description}</b> <span className="muted sm">{p.estimate} line {p.lineNo}</span></td>
                  <td>{p.basis !== "None" ? <span className="cd c-b">{p.basis}</span> : null}</td>
                  <td>{edit ? <>
                    <input className="cell-in" style={{ width: 170 }} list={`shops-${p.lineId}`} value={r.shop} placeholder="Shop the price came from" aria-label={`Reference shop for ${p.description}`}
                      onChange={(e) => { const hit = prices.find((x) => x.shop === e.target.value); set(p, { shop: e.target.value, ...(hit ? { price: String(hit.price) } : {}) }); }} />
                    <datalist id={`shops-${p.lineId}`}>{prices.map((x) => <option key={x.shop} value={x.shop}>{fmt(x.price)}</option>)}</datalist></> : r.shop}</td>
                  <td className="r">{edit ? <input className="cell-in num" style={{ width: 110 }} inputMode="decimal" aria-label={`Our price for ${p.description}`} value={r.price}
                    onChange={(e) => set(p, { price: e.target.value.replace(/[^0-9.]/g, "") })} /> : r.price ? fmt(Number(r.price)) : ""}</td>
                </tr>
              );
            })}
            <tr className="hl"><td colSpan={edit ? 4 : 3}><b>Quotation total</b> <span className="muted">{picked.length} of {toQuote.length} parts</span></td><td className="r"><b>{fmt(total)}</b></td></tr>
          </tbody>
        </table></div>
        {edit ? (
          <div className="row" style={{ gap: 10, padding: "12px 20px 16px", flexWrap: "wrap", alignItems: "flex-end" }}>
            <Field label="Sent on"><input className="inp" type="date" max={todayIso()} value={sentOn} onChange={(e) => setSentOn(e.target.value)} /></Field>
            <div style={{ flex: 1, minWidth: 220 }}><Field label="Note on the quotation"><input className="inp" value={notes} placeholder="Optional" onChange={(e) => setNotes(e.target.value)} /></Field></div>
            <button className="btn pri" disabled={send.isPending || picked.length === 0 || picked.some((p) => !(Number(row(p).price) > 0))} onClick={() => send.mutate()}>
              <Printer size={17} />Save and print quotation</button>
          </div>
        ) : null}
      </> : null}
      {d.quotations.length ? (
        <div style={{ borderTop: toQuote.length ? "1px solid var(--line)" : undefined }}>
          {d.quotations.map((q) => (
            <div key={q.no} className="lrow">
              <span><b>Quotation {q.no}</b>{q.quoteNo ? <span className="muted"> (no. {q.quoteNo})</span> : null} <span className="muted">sent {fmtDate(q.sentOn)}, {q.lines.length === 1 ? "1 part" : `${q.lines.length} parts`}{q.notes ? `, ${q.notes}` : ""}</span></span>
              <span className="row" style={{ gap: 12 }}><b>{fmt(q.total)}</b><Link className="btn sm" to={`/print/parts-quotation/${d.jobId}?no=${q.no}`}><Printer size={15} />Print</Link></span>
            </div>
          ))}
        </div>
      ) : null}
    </div>
  );
}

type PriceDraft = { allowed: string; shop: string; phone: string };

/**
 * The prices the assessor allowed after checking the garage's quotation, with the shop he named for each part.
 * Saving them adds a locked assessor revision to the estimate, the same record as his visits.
 */
function AssessorPricesPanel({ d, onSaved }: { d: JobPurchasing; onSaved: (n: JobPurchasing) => void }) {
  const qc = useQueryClient();
  const rows = d.parts.filter((p) => p.stage === "WithAssessor");
  const [draft, setDraft] = useState<Record<number, PriceDraft>>({});
  const [date, setDate] = useState(todayIso());
  const assessor = "";
  const [confirm, setConfirm] = useState(false);
  // The assessor's signed price sheet is attached first, like every amendment.
  const [sheets, setSheets] = useState<{ id: number; name: string }[]>([]);
  const [cam, setCam] = useState(false);
  const fileRef = useRef<HTMLInputElement>(null);
  // A sheet of several pages is attached page by page; every page goes with the prices.
  const attach = async (files: File[]) => {
    const got: { id: number; name: string }[] = [];
    for (const f of files) {
      const r = await uploadDocument(d.jobId, 3, f);
      if (r.error || !r.id) { toast("r", `${f.name}: ${r.error ?? "Upload failed."}`); continue; }
      got.push({ id: r.id, name: f.name });
    }
    if (got.length) { setSheets((x) => [...x, ...got]); toast("g", `${got.length} ${got.length === 1 ? "page" : "pages"} of the signed price sheet attached.`); }
    return got.length > 0;
  };
  const get = (p: PartRow) => draft[p.lineId] ?? { allowed: "", shop: "", phone: "" };
  const set = (p: PartRow, patch: Partial<PriceDraft>) => setDraft({ ...draft, [p.lineId]: { ...get(p), ...patch } });
  const filled = rows.filter((p) => get(p).allowed !== "");
  const save = useMutation({
    mutationFn: () => api.post<JobPurchasing>(`/api/jobs/${d.jobId}/assessor-prices`, {
      date, assessorName: assessor || null, sheetDocumentIds: sheets.map((x) => x.id),
      lines: filled.map((p) => ({ lineId: p.lineId, allowed: Number(get(p).allowed), shop: get(p).shop, phone: get(p).phone })),
    }),
    onSuccess: (n) => {
      onSaved(n); setDraft({}); setConfirm(false); setSheets([]);
      qc.invalidateQueries({ queryKey: ["job"] }); qc.invalidateQueries({ queryKey: ["estimate"] });
      toast("g", "Assessor's prices saved. Buy each part at that price or below.");
    },
    onError: (e) => { setConfirm(false); toast("r", (e as Error).message); },
  });
  if (rows.length === 0) return null;
  return (
    <div className="panel">
      <div className="hd"><h3>Prices the assessor allowed</h3><span className="muted sm">Type them in when his evaluation comes back</span></div>
      <div className="tw"><table className="t compact">
        <thead><tr><th>Part</th><th className="r">Our quote</th><th className="r">Allowed</th><th>Shop he named</th><th>Shop phone</th></tr></thead>
        <tbody>
          {rows.map((p) => {
            const r = get(p);
            return (
              <tr key={p.lineId}>
                <td><b>{p.description}</b> <span className="muted sm">quotation {p.quotationNo}, {fmtDate(p.quotedOn)}</span></td>
                <td className="r muted">{p.quotedPrice != null ? fmt(p.quotedPrice) : ""}</td>
                <td className="r"><input className="cell-in num" style={{ width: 110 }} inputMode="decimal" aria-label={`Allowed for ${p.description}`} value={r.allowed}
                  onChange={(e) => set(p, { allowed: e.target.value.replace(/[^0-9.]/g, "") })} /></td>
                <td><input className="cell-in" style={{ width: 170 }} value={r.shop} aria-label={`Shop for ${p.description}`} onChange={(e) => set(p, { shop: e.target.value })} /></td>
                <td><input className="cell-in" style={{ width: 120 }} value={r.phone} inputMode="tel" aria-label={`Shop phone for ${p.description}`} onChange={(e) => set(p, { phone: e.target.value })} /></td>
              </tr>
            );
          })}
        </tbody>
      </table></div>
      <div className="row" style={{ gap: 10, padding: "12px 20px 16px", flexWrap: "wrap", alignItems: "flex-end" }}>
        <Field label="Evaluation date"><input className="inp" type="date" max={todayIso()} value={date} onChange={(e) => setDate(e.target.value)} /></Field>
        <div className="field"><label>Signed price sheet</label>
          <div className="row" style={{ gap: 6 }}>
            {sheets.length ? <Chip kind="g"><Check size={13} />{sheets.length} {sheets.length === 1 ? "page" : "pages"}</Chip> : null}
            <button className="btn sm" onClick={() => setCam(true)}><Camera size={14} />{sheets.length ? "Page" : "Scan"}</button>
            <button className="btn sm" onClick={() => fileRef.current?.click()}><Upload size={14} />{sheets.length ? "Pages" : "Files"}</button></div></div>
        <input ref={fileRef} type="file" hidden multiple accept="application/pdf,image/jpeg,image/png,image/webp" onChange={(ev) => { const fs = Array.from(ev.target.files ?? []); if (fs.length) void attach(fs); ev.target.value = ""; }} />
        {cam ? <CameraCapture title="Assessor's signed price sheet" onClose={() => setCam(false)} onSave={(f) => attach([f])} /> : null}
        <span style={{ flex: 1 }} />
        <span className="muted sm">Leave a part empty if its price has not come yet.</span>
        <button className="btn pri" disabled={filled.length === 0 || sheets.length === 0 || save.isPending} title={sheets.length ? "" : "Attach the signed price sheet first"} onClick={() => setConfirm(true)}><Check size={17} />Save the assessor's prices</button>
      </div>
      {confirm ? (
        <Modal title="Save the assessor's prices" onClose={() => setConfirm(false)} width={480}>
          <div style={{ display: "grid", gap: 12 }}>
            <p>{filled.length === 1 ? "1 part" : `${filled.length} parts`} will be saved as a new assessor revision on the estimate, and the revision is locked like his visits. To correct a price later, enter it again; the change is kept as another revision.</p>
            <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={() => setConfirm(false)}>Go back</button>
              <button className="btn pri" disabled={save.isPending} onClick={() => save.mutate()}>Save and lock</button></div>
          </div>
        </Modal>
      ) : null}
    </div>
  );
}

/**
 * Salvage reports for the insurer: choose the replaced parts that go back (some are not asked for), print the report on the
 * letterhead, and upload the signed copy. The insurer can't be invoiced for a claim with parts until it is in.
 */
function SalvageReports({ jobId }: { jobId: number }) {
  const me = useMe();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ["salvage-reports", jobId], queryFn: () => api.get<SalvageReportsView>(`/api/jobs/${jobId}/salvage-reports`) });
  const [picked, setPicked] = useState<Record<number, number[]>>({});
  const [busy, setBusy] = useState<number | null>(null);
  const refresh = () => ["salvage-reports", "invoicing", "job"].forEach((k) => qc.invalidateQueries({ queryKey: [k] }));
  const make = useMutation({
    mutationFn: (claim: number) => api.post<SalvageReportRow>(`/api/jobs/${jobId}/salvage-reports`, { claimEstimateId: claim, lineIds: picked[claim] ?? [], date: null, note: "" }),
    onSuccess: (r, claim) => { refresh(); setPicked({ ...picked, [claim]: [] }); toast("g", `Salvage report SR${r.number} made. Print it, get it signed and upload the signed copy.`); window.open(`/print/salvage-report/${r.id}`, "_blank"); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const cancel = useMutation({
    mutationFn: (id: number) => api.post(`/api/salvage-reports/${id}/cancel`, {}),
    onSuccess: () => { refresh(); toast("g", "Salvage report cancelled. Its parts can go on a new one."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const upload = async (r: SalvageReportRow, file: File) => {
    setBusy(r.id);
    try {
      const up = await uploadDocument(jobId, 8, file);
      if (!up.id) { toast("r", up.error ?? "Upload failed."); return; }
      await api.post(`/api/salvage-reports/${r.id}/signed`, { documentId: up.id });
      refresh(); qc.invalidateQueries({ queryKey: ["documents"] });
      toast("g", `Signed copy of SR${r.number} uploaded.`);
    } catch (e) { toast("r", (e as Error).message); } finally { setBusy(null); }
  };
  const v = q.data;
  if (!v || v.claims.every((c) => c.parts.length === 0)) return null;
  return (
    <div className="panel">
      <div className="hd"><h3>Salvage report</h3><span className="muted sm">Parts handed back to the insurer. The insurer is invoiced once the signed copy is in.</span></div>
      {v.claims.filter((c) => c.parts.length).map((c) => {
        const mine = picked[c.claimEstimateId] ?? [];
        const free = c.parts.filter((p) => p.onReport == null);
        return (
          <div key={c.claimEstimateId} style={{ padding: "4px 20px 14px" }}>
            {v.claims.length > 1 ? <b>{c.name}</b> : null}
            {c.signed ? <div className="note g" style={{ margin: "8px 0" }}><Check size={17} />Signed salvage report is in for {c.name.toLowerCase()}.</div>
              : <div className="note a" style={{ margin: "8px 0" }}><Info size={17} />No signed salvage report yet for {c.name.toLowerCase()}.</div>}
            {free.length ? <>
              <div className="muted sm" style={{ margin: "6px 0" }}>Tick the parts the insurer asked for:</div>
              {free.map((p) => <label key={p.lineId} className="row" style={{ gap: 8, padding: "3px 0", cursor: "pointer" }}>
                <input type="checkbox" disabled={!v.canMake} checked={mine.includes(p.lineId)}
                  onChange={(e) => setPicked({ ...picked, [c.claimEstimateId]: e.target.checked ? [...mine, p.lineId] : mine.filter((x) => x !== p.lineId) })} />
                <span>{p.description}</span><span className="muted sm">{p.quantity !== 1 ? `${p.quantity} x, ` : ""}{p.estimate}</span></label>)}
              {v.canMake ? <button className="btn pri sm" style={{ marginTop: 8 }} disabled={!mine.length || make.isPending} onClick={() => make.mutate(c.claimEstimateId)}>
                <Printer size={15} />Make salvage report ({mine.length})</button> : null}
            </> : null}
          </div>
        );
      })}
      {v.reports.length ? <div style={{ borderTop: "1px solid var(--line)" }}>{v.reports.map((r) => (
        <div key={r.id} className="lrow" style={r.cancelled ? { opacity: 0.55 } : undefined}>
          <div><b>SR{r.number}</b>{v.claims.length > 1 ? <span className="muted sm"> {r.claim}</span> : null} <span className="muted sm">{fmtDate(r.date)}, {r.createdBy}</span>
            <div className="sm">{r.lines.map((l) => l.description).join(", ")}</div>
            <div className="muted sm">{r.cancelled ? "Cancelled" : r.signedDocumentId ? `Signed copy uploaded by ${r.signedBy}` : "Waiting for the signed copy"}</div></div>
          {r.cancelled ? null : <div className="row" style={{ gap: 6 }}>
            <a className="btn sm" href={`/print/salvage-report/${r.id}`} target="_blank" rel="noreferrer"><Printer size={15} />Print</a>
            {r.signedDocumentId ? <a className="btn sm" href={`/api/documents/${r.signedDocumentId}/file`} target="_blank" rel="noreferrer">Signed copy</a>
              : <label className={`btn sm pri ${busy === r.id ? "disabled" : ""}`}><Upload size={15} />{busy === r.id ? "Uploading..." : "Upload signed copy"}
                <input type="file" hidden accept="application/pdf,image/*" disabled={busy !== null} onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ""; if (f) upload(r, f); }} /></label>}
            {v.canMake && (!r.signedDocumentId || isTop(me)) ? <button className="btn sm" disabled={cancel.isPending} onClick={() => { if (confirm(`Cancel salvage report SR${r.number}?`)) cancel.mutate(r.id); }}>Cancel</button> : null}
          </div>}
        </div>))}</div> : null}
    </div>
  );
}
