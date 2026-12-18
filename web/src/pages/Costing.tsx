import { Fragment, useEffect, useMemo, useState } from "react";
import { SuggestInput } from "../Suggest";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useParams } from "react-router-dom";
import { Check, Lock, PackageCheck, Plus, Printer, Save, Trash2 } from "lucide-react";
import { api } from "../api";
import type { CostSheetPart, CostSheetView, Employee, LabourView, PaymentTerms, SheetLine, StockRow, SupplierRow, WorkSection } from "../types";
import { BillTag, Crumbs, Plate, can, fmt2, toast, useMe } from "../ui";
import { JobBar } from "../JobBar";

/** What is typed in for one line of the paper sheet. */
interface Entry { qty: string; colour: string; amount: string; supplierId: string; billNo: string; terms: PaymentTerms | ""; note: string }
interface Extra { key: string; part: CostSheetPart; stockItemId: string; qty: string; note: string }
interface LabourRow { section: WorkSection; description: string; amount: string; bill: string; employeeId: string }

const num = (v: string) => v.replace(/[^0-9.]/g, "");
/** Quantities may be written as the paper has them, a sum like 100+150+1000. */
const qtyIn = (v: string) => v.replace(/[^0-9.+]/g, "").replace(/\+{2,}/g, "+");
const qtyOf = (v: string | undefined) => (v ?? "").split("+").reduce((a, x) => a + (Number(x) || 0), 0);
/** A bill as the form keeps it: the claim's estimate id, or "c" for the customer's bill. */
const billKey = (id: number | null) => (id == null ? "c" : String(id));
const qtyText = (n: number | null | undefined) => (n == null || n === 0 ? "" : String(+n.toFixed(4)));
const lineKey = (l: SheetLine) => (l.rowId != null ? `r${l.rowId}` : l.kind === "Paint" ? `c${l.colourCode}` : `i${l.stockItemId}`);

function entryOf(l: SheetLine): Entry {
  return {
    qty: qtyText(l.quantity), colour: l.colourCode, amount: l.chargeAmount ? String(l.chargeAmount) : "",
    supplierId: l.supplierId ? String(l.supplierId) : "", billNo: l.billNo, terms: l.terms ?? "", note: l.note === "Issued by stores" ? "" : l.note,
  };
}

/** Amount for the typed quantity: what stores already issued at its cost, the rest at the stores or paint formula rate. */
function liveAmount(l: SheetLine, e: Entry | undefined): number | null {
  if (!e) return l.amount;
  if (l.kind === "Charge") return Number(e.amount) || 0;
  if (l.kind === "Paint" && e.colour.trim().toUpperCase() !== l.colourCode.trim().toUpperCase()) return null;
  const rate = l.rate ?? 0;
  const issuedValue = l.amount - Math.max(0, (l.quantity ?? 0) - l.issued) * rate;
  return Math.round((issuedValue + Math.max(0, qtyOf(e.qty) - l.issued) * rate) * 100) / 100;
}

/** With jobId the page sits inside the job page, without its own header. */
export function CostingPage({ jobId }: { jobId?: number } = {}) {
  const params = useParams();
  const id = jobId != null ? String(jobId) : params.id;
  const embedded = jobId != null;
  const me = useMe();
  const qc = useQueryClient();
  const data = useQuery({ queryKey: ["costing", id], queryFn: () => api.get<CostSheetView>(`/api/jobs/${id}/costing`) });
  const stock = useQuery({ queryKey: ["stock-items"], queryFn: () => api.get<StockRow[]>("/api/stock-items") });
  const shops = useQuery({ queryKey: ["suppliers"], queryFn: () => api.get<SupplierRow[]>("/api/suppliers") });
  const [entries, setEntries] = useState<Record<string, Entry>>({});
  const [extras, setExtras] = useState<Extra[]>([]);
  const [labour, setLabour] = useState<LabourRow[]>([]);
  const [signed, setSigned] = useState({ store: false, manager: false });
  const [note, setNote] = useState("");
  const [painterId, setPainterId] = useState("");
  const [dirty, setDirty] = useState(false);
  const staff = useQuery({ queryKey: ["employees"], queryFn: () => api.get<Employee[]>("/api/employees") });
  const c = data.data;

  useEffect(() => {
    if (!c || dirty) return;
    const all = [...c.paint, ...c.denting, ...c.insurance];
    setEntries(Object.fromEntries(all.map((l) => [lineKey(l), entryOf(l)])));
    setExtras([]);
    // Labour typed before bills existed has none; it goes on the job's first bill unless the job has that customer bill.
    const known = new Set((c.bills ?? []).map((b) => billKey(b.id)));
    const first = billKey(c.bills?.[0]?.id ?? null);
    setLabour(c.labour.filter((l) => l.section !== "Painting").flatMap((l) => l.lines.map((x) => ({ section: l.section, description: x.description, amount: String(x.amount),
      bill: known.has(billKey(x.billId)) ? billKey(x.billId) : first, employeeId: x.employeeId ? String(x.employeeId) : "" }))));
    setSigned({ store: c.signedByStoreKeeper, manager: c.signedByWorkshopManager });
    setNote(c.note);
    setPainterId("");
  }, [c, dirty]);

  const touch = () => setDirty(true);
  const setEntry = (k: string, patch: Partial<Entry>) => { touch(); setEntries((m) => ({ ...m, [k]: { ...m[k], ...patch } })); };

  const after = (d: CostSheetView, msg: string) => {
    setDirty(false); qc.setQueryData(["costing", id], d);
    for (const k of ["activity", "stores", "job", "work-order", "worker-pay"]) qc.invalidateQueries({ queryKey: [k] });
    toast("g", msg);
  };
  const save = useMutation({
    mutationFn: () => {
      const all = [...c!.paint, ...c!.denting, ...c!.insurance];
      const rows = all.map((l) => {
        const e = entries[lineKey(l)];
        return {
          rowId: l.rowId, part: l.part, stockItemId: l.rowId == null ? l.stockItemId : null, colourCode: e?.colour ?? "", quantity: qtyOf(e?.qty),
          amount: l.kind === "Charge" ? Number(e?.amount) || 0 : null, supplierId: e?.supplierId ? Number(e.supplierId) : null,
          billNo: e?.billNo ?? "", terms: e?.terms || null, note: e?.note ?? "",
        };
      });
      const more = extras.filter((x) => x.stockItemId).map((x) => ({ rowId: null, part: x.part, stockItemId: Number(x.stockItemId), colourCode: "", quantity: qtyOf(x.qty), amount: null, supplierId: null, billNo: "", terms: null, note: x.note }));
      return api.put<CostSheetView>(`/api/jobs/${id}/costing`, {
        version: c!.version, entries: [...rows, ...more],
        labour: labour.map((l) => ({ section: l.section, description: l.description, amount: Number(l.amount) || 0,
          bill: l.bill && l.bill !== "c" ? Number(l.bill) : null, employeeId: l.employeeId ? Number(l.employeeId) : null })),
        signedByStoreKeeper: signed.store, signedByWorkshopManager: signed.manager, note, painterId: painterId ? Number(painterId) : null,
      });
    },
    onSuccess: (d) => after(d, "Costing sheet saved."),
    onError: (e) => toast("r", (e as Error).message),
  });
  const lock = useMutation({
    mutationFn: () => api.post<CostSheetView>(`/api/jobs/${id}/costing/lock`, { version: c!.version }),
    onSuccess: (d) => after(d, "Checked and locked. Materials are out of stock and the team's pay is now owed."),
    onError: (e) => toast("r", (e as Error).message),
  });

  const live = useMemo(() => {
    if (!c) return { paint: 0, right: 0 };
    const sum = (ls: SheetLine[]) => ls.reduce((s, l) => s + (liveAmount(l, entries[lineKey(l)]) ?? l.amount), 0);
    const extra = (p: CostSheetPart) => extras.filter((x) => x.part === p).reduce((s, x) => s + qtyOf(x.qty) * (stock.data?.find((i) => String(i.id) === x.stockItemId)?.avgCost ?? 0), 0);
    const typed = labour.filter((l) => l.section === "Mechanical");
    const mech = typed.length ? typed.reduce((s, l) => s + (Number(l.amount) || 0), 0) : c.labour.find((l) => l.section === "Mechanical")?.amount ?? 0;
    return { paint: sum(c.paint) + extra("Paint"), right: sum(c.denting) + sum(c.insurance) + extra("Denting") + extra("InsuranceConsumables") + mech };
  }, [c, entries, extras, labour, stock.data]);

  if (data.error) return <div className="note r">{(data.error as Error).message}</div>;
  if (!c) return <div className="loading">Loading...</div>;
  const h = c.header;
  const locked = c.state === "Locked";
  const edit = c.canSave;
  const repaint = h.jobType === "Repaint";
  const mayLock = can(me, "CostSheetLock") && !locked;
  const sameTypist = mayLock && c.state === "Entered" && !c.canLock && c.enteredBy === me.displayName && me.role !== "Owner" && me.role !== "Admin";

  const part = (title: string, lines: SheetLine[], p: CostSheetPart, sub?: string) => (
    <>
      <tr className="sheet-part"><td colSpan={4}>{title}{sub ? <span className="muted"> {sub}</span> : null}</td></tr>
      {lines.map((l, i) => <SheetRow key={lineKey(l)} l={l} prev={lines[i - 1]} e={entries[lineKey(l)]} edit={edit} shops={shops.data ?? []} set={(x) => setEntry(lineKey(l), x)} />)}
      {extras.filter((x) => x.part === p).map((x) => (
        <tr key={x.key} className="sheet-extra">
          <td><select className="cell-in" aria-label="Stores item" value={x.stockItemId} onChange={(ev) => { touch(); setExtras(extras.map((y) => (y.key === x.key ? { ...y, stockItemId: ev.target.value } : y))); }}>
            <option value="">Choose the stores item</option>{stock.data?.filter((s) => s.isActive).map((s) => <option key={s.id} value={s.id}>{s.name} ({s.unit})</option>)}</select></td>
          <td className="r"><input className="cell-in num" aria-label="Quantity" value={x.qty} onChange={(ev) => { touch(); setExtras(extras.map((y) => (y.key === x.key ? { ...y, qty: qtyIn(ev.target.value) } : y))); }} />
            {x.qty.includes("+") ? <div className="muted sm">= {+qtyOf(x.qty).toFixed(4)}</div> : null}</td>
          <td className="r muted">{fmt2(stock.data?.find((s) => String(s.id) === x.stockItemId)?.avgCost)}</td>
          <td className="r"><button className="btn sm ghost" aria-label="Remove line" onClick={() => { touch(); setExtras(extras.filter((y) => y.key !== x.key)); }}><Trash2 size={14} /></button></td>
        </tr>
      ))}
      {edit ? <tr className="noprint"><td colSpan={4}><button className="linkbtn" onClick={() => { touch(); setExtras([...extras, { key: crypto.randomUUID(), part: p, stockItemId: "", qty: "", note: "" }]); }}><Plus size={14} />Add a line written below the printed rows</button></td></tr> : null}
    </>
  );

  return (
    <>
      {embedded ? null : <JobBar jobId={id} />}
      <div className={embedded ? "subbar" : "ph"}>
        {embedded ? <span className="muted">Type in the paper sheet: the quantities marked in the workshop (sums like 100+150 are fine) and the labour the workshop manager wrote, bill by bill. Rates come from stores and the paint formulas.</span>
        : <div><Crumbs items={[["Job cards", "/jobs"], [h.jobNo, `/jobs/${c.jobId}`], ["Costing sheet"]]} />
          <div className="row" style={{ gap: 12 }}><h1>Costing sheet</h1><Plate province={h.province} no={h.plateNo} size="lg" /><span className="muted">{h.jobNo}</span></div>
          <p>Type in the paper sheet: the quantities marked in the workshop and the labour the workshop manager wrote, bill by bill. Rates come from stores and the paint formulas, so the cost works itself out.</p></div>}
        <div className="acts noprint">
          <Link className="btn" to={`/print/costing/${c.jobId}`}><Printer size={17} />Blank sheet</Link>
          {c.state !== "Not entered" ? <Link className="btn" to={`/print/costing/${c.jobId}?filled=1`}><Printer size={17} />Filled sheet</Link> : null}
          {edit ? <button className="btn dark" disabled={!dirty || save.isPending} onClick={() => save.mutate()}><Save size={17} />{c.state === "Not entered" ? "Save the sheet" : "Save changes"}</button> : null}
          {mayLock ? <button className="btn pri" disabled={!c.canLock || dirty || lock.isPending} title={dirty ? "Save first" : c.blocking[0]} onClick={() => lock.mutate()}><Lock size={17} />Check and lock</button> : null}
        </div>
      </div>
      <div className="panel route">
        {c.steps.map((s) => (
          <div key={s.name} className={`st ${s.state === "done" ? "done" : s.state === "current" ? "cur" : ""}`}>
            <div className="dotx">{s.state === "done" ? <Check size={15} strokeWidth={3} /> : s.state === "current" ? <PackageCheck size={13} /> : null}</div>
            <b>{s.name}</b>{s.label ?? (s.state === "current" ? "Now" : "")}
          </div>
        ))}
      </div>
      {repaint ? <div className="note a">This is a repaint. Nothing is billed; the cost below is recorded as a loss.</div> : null}
      {!locked && c.blocking.length && c.state !== "Not entered" ? <div className="note a noprint">{c.blocking.join(" ")}</div> : null}
      {sameTypist ? <div className="note b noprint">You entered this sheet. The workshop manager or the owner checks it against the paper and locks it.</div> : null}

      <div className="panel sheet-head">
        <div><span>Customer</span><b>{h.customer || "-"}</b></div><div><span>Vehicle no.</span><b>{h.province} {h.plateNo}</b></div>
        <div><span>Address</span>{h.address || "-"}</div><div><span>Make</span>{h.make}</div>
        <div><span>Contact no.</span>{h.phone || "-"}</div><div />
        <div><span>Insurer</span>{h.insurer || "-"}</div><div><span>Job no.</span>{h.jobNo}</div>
      </div>

      <div className="sheet-cols">
        <div className="panel">
          <table className="t sheet">
            <colgroup><col /><col style={{ width: 92 }} /><col style={{ width: 88 }} /><col style={{ width: 104 }} /></colgroup>
            <thead><tr><th>Item</th><th className="r">Qty</th><th className="r">Rate</th><th className="r">Amount</th></tr></thead>
            <tbody>
              {part("Paint section", c.paint, "Paint")}
              <LabourBlock l={c.labour.find((x) => x.section === "Painting")} people={c.painters} who="Painter" painting={c.painting ?? null}
                jobId={c.jobId} sharesEditable={edit && !locked} manyBills={(c.bills?.length ?? 0) > 1}
                pick={edit && c.painters.length === 0 ? { value: painterId, staff: (staff.data ?? []).filter((e) => e.isActive), set: (v) => { touch(); setPainterId(v); } } : undefined} />
              <tr className="sheet-total"><td colSpan={3}>Total for materials</td><td className="r">{fmt2(live.paint)}</td></tr>
            </tbody>
          </table>
        </div>
        <div className="panel">
          <table className="t sheet">
            <colgroup><col /><col style={{ width: 92 }} /><col style={{ width: 88 }} /><col style={{ width: 104 }} /></colgroup>
            <thead><tr><th>Item</th><th className="r">Qty</th><th className="r">Rate</th><th className="r">Amount</th></tr></thead>
            <tbody>
              {part("Denting section", c.denting, "Denting")}
              {part("Insurance other consumable cost", c.insurance, "InsuranceConsumables", "(50%)")}
              {c.labour.filter((l) => l.section !== "Painting").map((l) => (
                <LabourEdit key={l.section} l={l} rows={labour} edit={edit} set={(rows) => { touch(); setLabour(rows); }}
                  people={l.section === "Denting" ? c.denters : l.people} bills={c.bills ?? []} staff={(staff.data ?? []).filter((e) => e.isActive)} />
              ))}
              <tr className="sheet-total"><td colSpan={3}>{c.labour.some((l) => l.section === "Mechanical") ? "Total, with mechanical labour" : "Total for materials"}</td><td className="r">{fmt2(live.right)}</td></tr>
            </tbody>
          </table>
        </div>
      </div>

      <div className="grid sheet-foot">
        <div className="panel" style={{ padding: "16px 20px", display: "grid", gap: 10 }}>
          <b style={{ fontSize: 16 }}>Signed on the paper</b>
          <label className="row chk"><input type="checkbox" disabled={!edit} checked={signed.store} onChange={(e) => { touch(); setSigned({ ...signed, store: e.target.checked }); }} />Store keeper signed</label>
          <label className="row chk"><input type="checkbox" disabled={!edit} checked={signed.manager} onChange={(e) => { touch(); setSigned({ ...signed, manager: e.target.checked }); }} />Workshop manager signed</label>
          <textarea className="inp" rows={3} disabled={!edit} placeholder="Anything written in the margin of the paper" value={note} onChange={(e) => { touch(); setNote(e.target.value); }} />
          <div className="muted sm">{c.enteredBy ? `Typed in by ${c.enteredBy}.` : "Not typed in yet."}{c.lockedBy ? ` Locked by ${c.lockedBy}.` : ""}</div>
        </div>
        <div className="panel" style={{ padding: "16px 20px" }}>
          <b style={{ fontSize: 16 }}>Job cost{dirty ? <span className="muted" style={{ fontWeight: 400 }}> (as last saved)</span> : null}</b>
          {/* Painting and denting each show materials and labour, then their cost, so the job's cost by kind of work is clear. */}
          {["Painting", "Denting", "Other"].map((g) => {
            const rows = c.summary.filter((s) => s.group === g && (s.amount !== 0 || s.isTotal || g !== "Other"));
            if (rows.length === 0) return null;
            return (
              <div key={g} className="costgrp">
                {g !== "Other" ? <div className="costgrp-hd">{g}</div> : <div className="costgrp-hd">Parts and other costs</div>}
                {rows.map((s) => <div key={s.name} className={`row ${s.isTotal ? "tot" : ""}`} style={{ justifyContent: "space-between", padding: "5px 0" }}><span>{s.name}</span><b>{fmt2(s.amount)}</b></div>)}
              </div>
            );
          })}
          <div className="row" style={{ justifyContent: "space-between", padding: "12px 0 4px", borderTop: "1px solid var(--line)", marginTop: 6 }}><b style={{ fontSize: 16 }}>{repaint ? "Loss on this repaint" : "Total cost"}</b><b style={{ fontSize: 22 }}>{fmt2(c.total)}</b></div>
        </div>
        {!repaint && c.selling ? <div className="panel" style={{ padding: "16px 20px" }}>
          <b style={{ fontSize: 16 }}>Materials at selling price{dirty ? <span className="muted" style={{ fontWeight: 400 }}> (as last saved)</span> : null}</b>
          <div className="muted sm" style={{ margin: "4px 0 8px" }}>{c.traditional
            ? "Billed to the customer in place of the estimate's miscellaneous. Items with no selling price are part of the labour."
            : "For reference. On an insurance claim the assessor allows the miscellaneous."}</div>
          {c.selling.length === 0 ? <div className="muted">No item on the sheet has a selling price. Set it on the item in Stores.</div>
            : c.selling.map((m) => <div key={m.itemId} className="row" style={{ justifyContent: "space-between", padding: "5px 0" }}>
              <span>{m.item} <span className="muted sm">{m.quantity} {m.unit} at {fmt2(m.rate)}</span></span><b>{fmt2(m.amount)}</b></div>)}
          {c.selling.length ? <div className="row tot" style={{ justifyContent: "space-between", padding: "8px 0 0", borderTop: "1px solid var(--line2)", marginTop: 4 }}>
            <b>{c.traditional ? "Charged to the customer" : "Selling value"}</b><b>{fmt2(c.selling.reduce((a, m) => a + m.amount, 0))}</b></div> : null}
        </div> : null}
      </div>
    </>
  );
}

function SheetRow({ l, prev, e, edit: canEdit, shops, set }: { l: SheetLine; prev?: SheetLine; e?: Entry; edit: boolean; shops: SupplierRow[]; set: (x: Partial<Entry>) => void }) {
  // Paint mixed in a colour no row names is shown for checking only; it is typed on a paint row.
  const edit = canEdit && !(l.kind === "Paint" && l.rowId == null);
  // Once locked, everything on the sheet has been taken from stores, so the "already given" note only helps while typing.
  const amount = liveAmount(l, e);
  const label = prev && prev.label === l.label && l.detail ? "" : l.label;
  const unit = l.unit ? ` ${l.unit}` : "";
  const qtyCell = l.kind === "Charge" ? <td /> : (
    <td className="r">{edit ? <><input className="cell-in num" inputMode="decimal" aria-label={`${l.label} ${l.detail} quantity`} value={e?.qty ?? ""} onChange={(ev) => set({ qty: qtyIn(ev.target.value) })} />
      {e?.qty.includes("+") ? <div className="muted sm">= {+qtyOf(e.qty).toFixed(4)}</div> : null}</>
      : <span>{qtyText(l.quantity)}{l.quantity ? (l.kind === "Paint" ? " g" : unit) : ""}</span>}</td>
  );
  return (
    <>
      <tr className={l.problem ? "sheet-bad" : undefined}>
        <td>
          <div className="sheet-item">
            <span>{label}{l.rowId == null && l.kind !== "Paint" ? <span className="muted sm"> {l.note || "extra line"}</span> : null}</span>
            {l.kind === "Paint" ? (edit ? <input className="cell-in code" aria-label={`${l.label} colour code`} placeholder="Code" value={e?.colour ?? ""} onChange={(ev) => set({ colour: ev.target.value.toUpperCase() })} />
              : <b>{l.colourCode}</b>) : l.detail ? <b>{l.detail}</b> : null}
          </div>
          {l.kind === "Paint" && l.colourName ? <div className="muted sm">{l.colourName}</div> : null}
          {l.issued > 0 && canEdit ? <div className="muted sm">Stores gave {+l.issued.toFixed(4)}{l.kind === "Paint" ? " g" : unit} already</div> : null}
          {l.problem ? <div className="sheet-msg">{l.problem}</div> : null}
        </td>
        {qtyCell}
        <td className="r muted">{l.kind === "Charge" ? "" : l.rate != null ? fmt2(l.rate) : ""}</td>
        <td className="r">{l.kind === "Charge" && edit ? <input className="cell-in num" inputMode="decimal" aria-label={`${l.label} amount`} value={e?.amount ?? ""} onChange={(ev) => set({ amount: num(ev.target.value) })} />
          : amount == null ? <span className="muted sm">On save</span> : amount ? fmt2(amount) : ""}</td>
      </tr>
      {l.kind === "Charge" && (Number(e?.amount) > 0 || l.chargeAmount) ? (
        <tr className="sheet-sub"><td colSpan={4}>
          {edit ? (
            <div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
              <select className="cell-in" style={{ width: 170 }} aria-label="Shop" value={e?.supplierId ?? ""} onChange={(ev) => set({ supplierId: ev.target.value })}>
                <option value="">Shop</option>{shops.filter((s) => s.isActive).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select>
              <input className="cell-in" style={{ width: 100 }} aria-label="Bill number" placeholder="Bill no." value={e?.billNo ?? ""} onChange={(ev) => set({ billNo: ev.target.value })} />
              <div className="seg sm">{(["Cash", "Credit"] as PaymentTerms[]).map((t) => <button key={t} className={e?.terms === t ? "on" : ""} onClick={() => set({ terms: t })}>{t}</button>)}</div>
            </div>
          ) : <span className="muted">{shops.find((s) => s.id === l.supplierId)?.name ?? ""}, bill {l.billNo}, {l.terms?.toLowerCase()}</span>}
        </td></tr>
      ) : null}
    </>
  );
}

/** When the work order names no painter, the accountant picks the one the workshop manager told him. */
function LabourBlock({ l, people, who, pick, painting, jobId, sharesEditable, manyBills }: { l?: LabourView; people: string[]; who: string;
  pick?: { value: string; staff: Employee[]; set: (v: string) => void };
  painting: CostSheetView["painting"]; jobId: number; sharesEditable: boolean; manyBills: boolean }) {
  if (!l) return null;
  const byPanels = !!painting?.byPanels && painting.lines.length > 0;
  return (
    <>
      <tr className="sheet-part"><td colSpan={4}>Painting labour</td></tr>
      {byPanels ? <PaintShares p={painting!} jobId={jobId} editable={sharesEditable} manyBills={manyBills} />
        : <tr><td colSpan={3}>{l.note}</td><td className="r"><b>{fmt2(l.amount)}</b></td></tr>}
      {byPanels ? <tr><td colSpan={3}><b>Painting labour</b> <span className="muted sm">{l.note}</span></td><td className="r"><b>{fmt2(l.amount)}</b></td></tr> : null}
      {l.byBill && l.byBill.length > 1 ? l.byBill.map((b) => <tr key={b.bill} className="sheet-sub"><td colSpan={3}><BillTag name={b.bill} /> <span className="muted sm">{b.note}</span></td><td className="r">{fmt2(b.amount)}</td></tr>) : null}
      <tr><td colSpan={4}><span className="muted">{who} name </span>{pick ? (
        <select className="cell-in" style={{ width: 220, marginLeft: 6 }} value={pick.value} aria-label="Painter" onChange={(e) => pick.set(e.target.value)}>
          <option value="">Not on the work order, choose</option>
          {[...pick.staff].sort((a, b) => (a.trade === "Painter" ? 0 : 1) - (b.trade === "Painter" ? 0 : 1) || a.name.localeCompare(b.name)).map((e) => <option key={e.id} value={e.id}>{e.name}</option>)}
        </select>) : <b>{people.join(", ") || "Not on the work order"}</b>}</td></tr>
    </>
  );
}

function LabourEdit({ l, rows, edit, set, people, bills, staff }: { l: LabourView; rows: LabourRow[]; edit: boolean; set: (r: LabourRow[]) => void; people: string[];
  bills: { id: number | null; name: string }[]; staff: Employee[] }) {
  const mine = rows.map((r, i) => ({ r, i })).filter((x) => x.r.section === l.section);
  const upd = (i: number, patch: Partial<LabourRow>) => set(rows.map((r, j) => (j === i ? { ...r, ...patch } : r)));
  const title = l.section === "Mechanical" ? "Mechanical section (labour)" : `${l.title} (labour)`;
  const many = bills.length > 1;
  const billName = (k: string) => bills.find((b) => billKey(b.id) === k)?.name ?? "";
  const nobody = people.length === 0;
  return (
    <>
      <tr className="sheet-part"><td colSpan={3}>{title}</td><td className="r muted sm">Labour</td></tr>
      {mine.length === 0 && !edit ? <tr><td colSpan={3} className="muted">{l.note || "Nothing written"}</td><td className="r">{l.amount ? fmt2(l.amount) : ""}</td></tr> : null}
      {mine.length === 0 && edit && l.amount ? <tr><td colSpan={3} className="muted">{l.note}</td><td className="r">{fmt2(l.amount)}</td></tr> : null}
      {mine.map(({ r, i }) => (
        <Fragment key={i}>
          <tr>
            <td colSpan={3}>{edit ? <SuggestInput field="labour.description" className="cell-in" aria-label="Work done" placeholder="Work done" value={r.description} onChange={(v) => upd(i, { description: v })} /> : r.description}</td>
            <td className="r">{edit ? <input className="cell-in num" inputMode="decimal" aria-label="Labour amount" value={r.amount} onChange={(e) => upd(i, { amount: num(e.target.value) })} /> : fmt2(Number(r.amount))}</td>
          </tr>
          <tr className="sheet-sub"><td colSpan={4}>
            {edit ? (
              <div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
                {many ? <select className="cell-in" style={{ width: 120 }} aria-label="Bill" value={r.bill} onChange={(e) => upd(i, { bill: e.target.value })}>
                  {bills.map((b) => <option key={billKey(b.id)} value={billKey(b.id)}>{b.name}</option>)}</select> : null}
                <select className="cell-in" style={{ width: 200 }} aria-label="Paid to" value={r.employeeId} onChange={(e) => upd(i, { employeeId: e.target.value })}>
                  <option value="">{nobody ? "Choose who is paid" : `The team: ${people.join(", ")}`}</option>
                  {staff.map((e) => <option key={e.id} value={e.id}>{e.name}</option>)}</select>
                <span style={{ flex: 1 }} />
                <button className="btn sm ghost" aria-label="Remove labour line" onClick={() => set(rows.filter((_, j) => j !== i))}><Trash2 size={14} /></button>
              </div>
            ) : <span className="row" style={{ gap: 6 }}>{many ? <BillTag name={billName(r.bill)} /> : null}<span className="muted sm">{staff.find((e) => String(e.id) === r.employeeId)?.name ?? (people.join(", ") || "Nobody named")}</span></span>}
          </td></tr>
        </Fragment>
      ))}
      {edit ? <tr className="noprint"><td colSpan={4}><button className="linkbtn" onClick={() => set([...rows, { section: l.section, description: "", amount: "", bill: billKey(bills[0]?.id ?? null), employeeId: "" }])}><Plus size={14} />Add a labour line</button></td></tr> : null}
      {l.byBill && l.byBill.length > 1 && !edit ? l.byBill.map((b) => <tr key={b.bill}><td colSpan={3}><BillTag name={b.bill} /></td><td className="r">{fmt2(b.amount)}</td></tr>) : null}
      {l.section === "Denting" ? <tr><td colSpan={4}><span className="muted">Denter on the work order </span><b>{people.join(", ") || "Nobody yet"}</b></td></tr>
        : people.length ? <tr><td colSpan={4} className="muted sm">On this section: {people.join(", ")}</td></tr> : null}
    </>
  );
}

const SHARES: [number, string][] = [[0.25, "\u00bc"], [0.5, "\u00bd"], [0.75, "\u00be"], [1, "Full"]];
const shareText = (n: number) => SHARES.find(([v]) => v === n)?.[1] ?? `${n.toLocaleString("en-LK", { maximumFractionDigits: 2 })} panels`;

/**
 * Each painted line, with the share of a panel the painter is paid as the workshop manager noted it. A click saves it at
 * once; the amount is the share times the rate per panel. A full paint line can count more than one panel.
 */
function PaintShares({ p, jobId, editable, manyBills }: { p: NonNullable<CostSheetView["painting"]>; jobId: number; editable: boolean; manyBills: boolean }) {
  const qc = useQueryClient();
  const save = useMutation({
    mutationFn: (next: { lineId: number; panels: number }) => api.put(`/api/jobs/${jobId}/paint-panels`, {
      jobVersion: p.jobVersion, rate: p.rateSet ? p.rate : null,
      counts: p.lines.map((l) => ({ lineId: l.lineId, panels: l.lineId === next.lineId ? next.panels : l.panels })),
    }),
    onSuccess: (_, v) => {
      for (const k of ["costing", "work-order", "worker-pay", "job"]) qc.invalidateQueries({ queryKey: [k] });
      const l = p.lines.find((x) => x.lineId === v.lineId);
      toast("g", `${l?.description ?? "Line"}: ${shareText(v.panels)}, ${fmt2(Math.round(v.panels * p.rate * 100) / 100)}.`);
    },
    onError: (e) => { toast("r", (e as Error).message); qc.invalidateQueries({ queryKey: ["costing"] }); },
  });
  return (
    <>
      <tr className="sheet-sub"><td colSpan={4} className="muted sm">
        {editable ? "Pick the share of each panel from the workshop manager's note. " : ""}Rate {fmt2(p.rate)} a panel{p.rateSet ? " on this job" : ""}.</td></tr>
      {p.lines.map((l) => {
        const more = l.panels > 1;
        return (
          <tr key={l.lineId} className="sheet-sub">
            <td colSpan={2}>{l.lineNo}. {l.description}{manyBills ? <> <BillTag name={l.billName} /></> : null}</td>
            <td className="r" style={{ whiteSpace: "nowrap" }}>
              {editable ? <span className="seg" role="group" aria-label={`Share of a panel for ${l.description}`}>
                {SHARES.map(([v, t]) => <button type="button" key={v} className={l.panels === v ? "on" : ""} disabled={save.isPending}
                  aria-pressed={l.panels === v} onClick={() => l.panels !== v && save.mutate({ lineId: l.lineId, panels: v })}>{t}</button>)}
                <button type="button" className={more ? "on" : ""} disabled={save.isPending || l.panels >= 10} title="More than one panel (a full paint)"
                  onClick={() => save.mutate({ lineId: l.lineId, panels: Math.max(1, l.panels) + 1 })}>{more ? shareText(l.panels) : "+1"}</button>
                {more ? <button type="button" disabled={save.isPending} title="One panel less" onClick={() => save.mutate({ lineId: l.lineId, panels: l.panels - 1 })}>-1</button> : null}
              </span> : <span className="muted">{shareText(l.panels)}</span>}
            </td>
            <td className="r">{fmt2(Math.round(l.panels * p.rate * 100) / 100)}</td>
          </tr>
        );
      })}
    </>
  );
}
