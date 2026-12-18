import { Fragment, useState } from "react";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "react-router-dom";
import { ArrowDown, ArrowLeftRight, ArrowUp, Boxes, Check, ListChecks, Trash2, ClipboardCheck, Info, Package, PackageCheck, PackageOpen, Plus, Search, TriangleAlert, Truck } from "lucide-react";
import { api, ApiError } from "../api";
import type { CostRow, CostRowKind, CostSheetPart, ItemChangeRow, JobListItem, Page, PaymentTerms, StockCategory, StockRow, StoresOverview, SupplierRow, WorkSection } from "../types";
import { Avatar, Chip, Crumbs, Field, Modal, Plate, WORK_SECTION, can, fmt, fmt2, toast, useMe } from "../ui";
import { SalvagePanel } from "./Salvage";

const CATS: StockCategory[] = ["Paint", "Consumables", "Mechanical", "Parts", "Other"];
const SECTIONS: WorkSection[] = ["Painting", "Denting", "Misc", "Mechanical", "SpareParts"];
const qty = (n: number) => (Math.round(n * 1000) / 1000).toString();

function refreshStores(qc: ReturnType<typeof useQueryClient>) {
  for (const k of ["stores", "stock-items", "costing", "paint-bases", "purchasing", "activity"]) qc.invalidateQueries({ queryKey: [k] });
}

/** Search for an open job by plate, job number or customer. */
export function JobPicker({ value, onChange }: { value: JobListItem | null; onChange: (j: JobListItem | null) => void }) {
  const [q, setQ] = useState("");
  const list = useQuery({
    queryKey: ["job-pick", q], enabled: q.trim().length >= 2, placeholderData: keepPreviousData,
    queryFn: () => api.get<Page<JobListItem>>(`/api/jobs?q=${encodeURIComponent(q.trim())}&size=8`),
  });
  if (value) return (
    <div className="inp row" style={{ justifyContent: "space-between" }}><span className="row"><Plate province={value.province} no={value.plateNo} /><span className="muted sm">{value.jobNo}</span></span>
      <button type="button" className="link" onClick={() => onChange(null)}>Change</button></div>
  );
  const open = list.data?.items.filter((j) => j.status !== "Closed" && j.status !== "Cancelled") ?? [];
  return (
    <div className="pop">
      <div className="inp"><Search size={16} className="muted" /><input style={{ border: "none", outline: "none", flex: 1, font: "inherit" }} value={q} placeholder="Plate or job number" onChange={(e) => setQ(e.target.value)} aria-label="Find a job" /></div>
      {q.trim().length >= 2 ? (
        <div className="menu" style={{ left: 0, right: "auto", minWidth: 280 }}>
          {open.length === 0 ? <div className="muted" style={{ padding: 10 }}>No open job found.</div> : open.map((j) => (
            <button key={j.id} type="button" className="menu-item row" onClick={() => { onChange(j); setQ(""); }}><Plate province={j.province} no={j.plateNo} /><span>{j.vehicle}, {j.jobNo}</span></button>
          ))}
        </div>
      ) : null}
    </div>
  );
}

export function StoresPage() {
  const me = useMe();
  const qc = useQueryClient();
  const edit = can(me, "StoresEdit");
  const data = useQuery({ queryKey: ["stores"], queryFn: () => api.get<StoresOverview>("/api/stores"), refetchInterval: 30_000 });
  const [find, setFind] = useState("");
  const [modal, setModal] = useState<"" | "grn" | "adjust" | "issue" | "item" | "rows" | "opening">("");
  const [rateItem, setRateItem] = useState<StockRow | null>(null);
  const [editItem, setEditItem] = useState<StockRow | null>(null);
  const act = useMutation({
    mutationFn: ({ url, body }: { url: string; body?: unknown }) => api.post(url, body ?? {}),
    onSuccess: () => refreshStores(qc),
    onError: (e) => toast("r", (e as Error).message),
  });
  const o = data.data;
  if (data.isLoading || !o) return <div className="loading">Loading...</div>;
  const waiting = o.requests.filter((r) => r.state === "Waiting").length;
  const stock = o.stock.filter((s) => !find || s.name.toLowerCase().includes(find.toLowerCase()));
  return (
    <>
      <div className="ph">
        <div><Crumbs items={[["Home", "/"], ["Stores"]]} /><h1>Stores</h1><p>Issue materials to job sections and keep stock in view.</p></div>
        {edit || can(me, "CostSheetRows") ? <div className="acts">
          {can(me, "CostSheetRows") ? <button className="btn" onClick={() => setModal("rows")}><ListChecks size={17} />Costing sheet rows</button> : null}
          {edit ? <>
          <button className="btn" onClick={() => setModal("item")}><Plus size={17} />New item</button>
          {o.stock.some((x) => x.qty === 0 && x.avgCost === 0) ? <button className="btn" onClick={() => setModal("opening")}><Boxes size={17} />Opening stock</button> : null}
          <button className="btn" onClick={() => setModal("issue")}><PackageOpen size={17} />Issue to a job</button>
          <button className="btn" onClick={() => setModal("adjust")}><ArrowLeftRight size={17} />Stock adjustment</button>
          <button className="btn dark" onClick={() => setModal("grn")}><PackageCheck size={17} />Goods received</button>
          </> : null}
        </div> : null}
      </div>
      <div className="grid kpis">
        <div className="panel kpi"><div className="lab"><Boxes size={17} />Stock value</div><div className="val">{fmt(Math.round(o.stockValue))}</div><div className="sub">{o.items} items</div></div>
        <div className="panel kpi"><div className="lab"><TriangleAlert size={17} />Below reorder level</div><div className="val">{o.belowReorder}</div><div className="sub">{o.belowReorder ? "Order these soon" : "Nothing to reorder"}</div></div>
        <div className="panel kpi"><div className="lab"><ClipboardCheck size={17} />Issued today</div><div className="val">{o.issuedToday}</div><div className="sub">{waiting} {waiting === 1 ? "request" : "requests"} waiting</div></div>
        <div className="panel kpi"><div className="lab"><Truck size={17} />Owed to shops</div><div className="val">{fmt(Math.round(o.owedToShops))}</div><div className="sub">{o.shopsOwed} {o.shopsOwed === 1 ? "shop" : "shops"}</div></div>
      </div>
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr)", alignItems: "start" }}>
        <div style={{ display: "grid", gap: 16 }}>
          <div className="panel">
            <div className="hd"><h3>Material requests</h3><div className="r">{waiting ? <Chip kind="a">{waiting} waiting</Chip> : null}</div></div>
            {o.requests.length === 0 ? <div className="empty">No requests waiting.</div> : o.requests.map((r) => (
              <div key={r.id} className="att">
                <Avatar name={r.employee ?? "Workshop"} size={40} />
                <div style={{ flex: 1 }}>
                  <div className="row" style={{ flexWrap: "wrap", gap: 6 }}><b>{r.employee ?? "Workshop"}</b><span className="muted">for</span><Plate province={r.province} no={r.plateNo} /><span className="muted">-{r.code}</span></div>
                  <div style={{ marginTop: 6 }}><b>{r.item}</b>, {qty(r.quantity)} {r.unit} {r.extra ? <Chip kind="a">Extra{r.approved ? ", approved" : ""}</Chip> : <Chip kind="n">Standard</Chip>}
                    {r.state === "Held" ? <> <Chip kind="b">Held</Chip></> : null}</div>
                  {r.reason ? <p>"{r.reason}"</p> : null}
                  {r.storeNote ? <p>Stores: {r.storeNote}</p> : null}
                </div>
                <div className="row" style={{ gap: 8, alignSelf: "center" }}>
                  {r.extra && !r.approved && can(me, "WorkOrdersEdit") ? <button className="btn sm" onClick={() => act.mutate({ url: `/api/material-requests/${r.id}/approve`, body: { version: r.version } })}>Approve extra</button> : null}
                  {edit && r.state === "Waiting" ? <button className="btn" onClick={() => act.mutate({ url: `/api/material-requests/${r.id}/hold`, body: { version: r.version, note: "" } })}>Hold</button> : null}
                  {edit ? <button className="btn pri" disabled={act.isPending || (r.extra && !r.approved)} title={r.extra && !r.approved ? "Waiting for the workshop manager" : undefined}
                    onClick={() => act.mutate({ url: `/api/material-requests/${r.id}/issue`, body: { version: r.version } })}><Check size={16} />Issue</button> : null}
                </div>
              </div>
            ))}
            <div style={{ padding: "0 20px 16px" }}><div className="note b"><Info size={17} />Extra issues above the standard quantity need the workshop manager's approval. The reason stays on the job's costing sheet.</div></div>
            {o.recent.length ? <div style={{ padding: "0 20px 14px" }}><b>Issued recently</b>
              {o.recent.map((m) => <div key={m.id} className="row" style={{ justifyContent: "space-between", padding: "9px 0", borderBottom: "1px solid var(--line2)" }}>
                <span>{m.item}, {qty(m.quantity)} {m.unit}</span>
                {m.plateNo ? <Link to={`/jobs/${m.jobId}/costing`} className="row" style={{ gap: 6, textDecoration: "none" }}><Plate province={m.province ?? undefined} no={m.plateNo} /><span className="muted">-{m.section ? { Denting: "DT", Painting: "PT", SpareParts: "SP", Mechanical: "MC", Misc: "MS" }[m.section] : ""}</span></Link> : null}
              </div>)}</div> : null}
          </div>
          {can(me, "StoreEditsApprove") ? <ItemChanges /> : null}
          <PartsToReceive o={o} edit={edit} act={(url) => act.mutate({ url })} busy={act.isPending} />
          <SalvagePanel />
        </div>
        <div className="panel">
          <div className="hd"><h3>Stock levels</h3><div className="r"><div className="inp sm" style={{ width: 220 }}><Search size={15} /><input style={{ border: "none", outline: "none", flex: 1, font: "inherit" }} placeholder="Find an item" value={find} onChange={(e) => setFind(e.target.value)} aria-label="Find an item" /></div></div></div>
          {o.stock.some((x) => x.isActive && x.sellingPrice == null) ? <div className="note a" style={{ margin: "0 16px 12px" }}><TriangleAlert size={17} />
            {o.stock.filter((x) => x.isActive && x.sellingPrice == null).length} items have no selling price. Use Edit to set one; a personal job's bill waits until every item used has a price.</div> : null}
          {stock.length === 0 ? <div className="empty">{o.stock.length === 0 ? "No items yet. Add the items the stores keep." : "No item matches."}</div> : (
            <div className="tw"><table className="t">
              <thead><tr><th>Item</th><th>In stock</th><th className="r">Rate (LKR)</th><th className="r">Selling price</th><th className="r">Value (LKR)</th><th>Status</th></tr></thead>
              <tbody>{stock.map((s) => {
                const pct = s.reorderLevel > 0 ? Math.min(100, (100 * s.qty) / (s.reorderLevel * 2)) : 100;
                const kind = s.status === "Reorder" ? "r" : s.status === "Getting low" ? "a" : "g";
                return (
                  <tr key={s.id}><td><b>{s.name}</b><div className="muted sm">{s.category}{edit || can(me, "StoreEditsApprove") ? <> <button className="link sm" onClick={() => setEditItem(s)}>Edit</button></> : null}</div>
                    {s.changeWaiting ? <Chip kind="a">Change waiting for the owner</Chip> : null}</td>
                    <td><b>{qty(s.qty)} {s.unit}</b> {s.reorderLevel ? <span className="muted sm">min {qty(s.reorderLevel)} {s.unit}</span> : null}
                      <div className={`bar lvl-${kind}`} style={{ marginTop: 6, width: 150 }}><i style={{ width: `${pct}%` }} /></div></td>
                    <td className="r">{fmt2(s.avgCost)}{edit ? <div><button className="link sm" onClick={() => setRateItem(s)}>Change rate</button></div> : null}</td>
                    <td className="r">{s.sellingPrice != null ? fmt2(s.sellingPrice) : <span className="neg sm"><b>Not set</b></span>}</td>
                    <td className="r">{fmt(s.value)}</td><td><Chip kind={kind}>{s.status}</Chip></td></tr>
                );
              })}</tbody>
            </table></div>
          )}
        </div>
      </div>
      {modal === "grn" ? <GoodsReceived stock={o.stock} onClose={() => setModal("")} /> : null}
      {rateItem ? <RateChange item={rateItem} onClose={() => setRateItem(null)} /> : null}
      {modal === "adjust" ? <Adjust stock={o.stock} onClose={() => setModal("")} /> : null}
      {modal === "opening" ? <OpeningStock stock={o.stock} onClose={() => setModal("")} /> : null}
      {modal === "issue" ? <IssueToJob stock={o.stock} onClose={() => setModal("")} /> : null}
      {modal === "item" ? <NewItem onClose={() => setModal("")} /> : null}
      {editItem ? <EditItem item={editItem} onClose={() => setEditItem(null)} /> : null}
      {modal === "rows" ? <CostSheetRowsEditor onClose={() => setModal("")} /> : null}
    </>
  );
}

function PartsToReceive({ o, edit, act, busy }: { o: StoresOverview; edit: boolean; act: (url: string) => void; busy: boolean }) {
  return (
    <div className="panel">
      <div className="hd"><Package size={18} /><h3>Parts from shops</h3><div className="r">{o.parts.length}</div></div>
      {o.parts.length === 0 ? <div className="empty">No bought parts waiting for the stores.</div> : o.parts.map((p) => (
        <div key={p.billLineId} className="lrow">
          <div><b>{p.description}</b><div className="muted sm">{p.supplier}, bill {p.billNo}</div></div>
          <div className="row" style={{ gap: 8 }}>
            <Link to={`/purchasing/${p.jobId}`}><Plate province={p.province} no={p.plateNo} /></Link>
            {p.receivedAt ? <Chip kind="g">GRN done</Chip> : <Chip kind="a">Waiting</Chip>}
            {edit ? (p.receivedAt ? <button className="btn sm pri" disabled={busy} onClick={() => act(`/api/bill-lines/${p.billLineId}/allocate`)}>Allocate to job</button>
              : <button className="btn sm" disabled={busy} onClick={() => act(`/api/bill-lines/${p.billLineId}/receive`)}>Received</button>) : null}
          </div>
        </div>
      ))}
    </div>
  );
}

function ItemSelect({ stock, value, onChange }: { stock: StockRow[]; value: string; onChange: (v: string) => void }) {
  return (
    <select className="inp" value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">Choose an item</option>
      {CATS.map((c) => { const items = stock.filter((s) => s.category === c); return items.length ? <optgroup key={c} label={c}>{items.map((s) => <option key={s.id} value={s.id}>{s.name} ({qty(s.qty)} {s.unit})</option>)}</optgroup> : null; })}
    </select>
  );
}

function GoodsReceived({ stock, onClose }: { stock: StockRow[]; onClose: () => void }) {
  const qc = useQueryClient();
  const shops = useQuery({ queryKey: ["suppliers"], queryFn: () => api.get<SupplierRow[]>("/api/suppliers") });
  const [supplierId, setSupplierId] = useState("");
  const [billNo, setBillNo] = useState("");
  const [terms, setTerms] = useState<PaymentTerms>("Credit");
  const [lines, setLines] = useState([{ itemId: "", quantity: "", unitCost: "" }]);
  const [err, setErr] = useState<ApiError | null>(null);
  const total = lines.reduce((a, l) => a + Number(l.quantity || 0) * Number(l.unitCost || 0), 0);
  const save = useMutation({
    mutationFn: () => api.post("/api/stores/goods-received", { supplierId: Number(supplierId), billNo, terms, billDate: null,
      lines: lines.filter((l) => l.itemId).map((l) => ({ itemId: Number(l.itemId), quantity: Number(l.quantity), unitCost: Number(l.unitCost) })) }),
    onSuccess: () => { refreshStores(qc); toast("g", "Goods received and added to stock."); onClose(); },
    onError: (e) => setErr(e as ApiError),
  });
  const set = (i: number, k: string, v: string) => setLines(lines.map((l, j) => (j === i ? { ...l, [k]: v } : l)));
  return (
    <Modal title="Goods received" onClose={onClose} width={720}>
      <div style={{ display: "grid", gap: 12 }}>
        <div className="grid" style={{ gridTemplateColumns: "1.4fr 1fr auto", gap: 12 }}>
          <Field label="Shop"><select className="inp" value={supplierId} onChange={(e) => setSupplierId(e.target.value)}><option value="">Choose</option>
            {shops.data?.filter((s) => s.isActive).map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></Field>
          <Field label="Bill number" error={err?.field === "billNo" ? err.message : null}><input className="inp" value={billNo} onChange={(e) => setBillNo(e.target.value)} /></Field>
          <Field label="Payment"><div className="seg">{(["Credit", "Cash"] as PaymentTerms[]).map((t) => <button key={t} className={terms === t ? "on" : ""} onClick={() => setTerms(t)}>{t}</button>)}</div></Field>
        </div>
        <table className="t compact"><thead><tr><th>Item</th><th className="r">Quantity</th><th className="r">Cost each</th><th className="r">Amount</th></tr></thead><tbody>
          {lines.map((l, i) => (
            <tr key={i}><td style={{ width: "50%" }}><ItemSelect stock={stock} value={l.itemId} onChange={(v) => set(i, "itemId", v)} /></td>
              <td className="r"><input className="cell-in num" style={{ width: 90 }} inputMode="decimal" value={l.quantity} onChange={(e) => set(i, "quantity", e.target.value.replace(/[^0-9.]/g, ""))} aria-label="Quantity" /></td>
              <td className="r"><input className="cell-in num" style={{ width: 100 }} inputMode="decimal" value={l.unitCost} onChange={(e) => set(i, "unitCost", e.target.value.replace(/[^0-9.]/g, ""))} aria-label="Cost each" /></td>
              <td className="r">{fmt2(Number(l.quantity || 0) * Number(l.unitCost || 0))}</td></tr>
          ))}
          <tr className="hl"><td><button className="btn sm" onClick={() => setLines([...lines, { itemId: "", quantity: "", unitCost: "" }])}><Plus size={14} />Another item</button></td><td /><td className="r"><b>Total</b></td><td className="r"><b>{fmt2(total)}</b></td></tr>
        </tbody></table>
        {err && err.field !== "billNo" ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span className="muted" style={{ flex: 1 }}>The bill goes to {terms === "Credit" ? "credit bills to pay" : "cash paid today"}.</span><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={!supplierId || !billNo.trim() || save.isPending || !lines.some((l) => l.itemId)} onClick={() => save.mutate()}>Add to stock</button></div>
      </div>
    </Modal>
  );
}

function Adjust({ stock, onClose }: { stock: StockRow[]; onClose: () => void }) {
  const qc = useQueryClient();
  const [itemId, setItemId] = useState("");
  const [counted, setCounted] = useState("");
  const [reason, setReason] = useState("");
  const [cost, setCost] = useState("");
  const item = stock.find((s) => String(s.id) === itemId);
  const diff = item && counted !== "" ? Math.round((Number(counted) - item.qty) * 10000) / 10000 : 0;
  const needCost = diff > 0 && item?.avgCost === 0;
  const m = useMutation({
    mutationFn: () => api.post("/api/stores/adjust", { itemId: Number(itemId), quantity: diff, reason, unitCost: diff > 0 && cost !== "" ? Number(cost) : null }),
    onSuccess: () => { refreshStores(qc); toast("g", "Stock adjusted."); onClose(); },
    onError: (e) => toast("r", (e as Error).message),
  });
  return (
    <Modal title="Stock adjustment" onClose={onClose} width={480}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted">Enter what was counted. The difference is recorded with your reason and shown in the accounts.</p>
        <Field label="Item"><ItemSelect stock={stock} value={itemId} onChange={setItemId} /></Field>
        <Field label={`Counted${item ? ` (${item.unit})` : ""}`}><input className="inp" inputMode="decimal" value={counted} onChange={(e) => setCounted(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
        {item && counted !== "" ? <div className={`note ${diff < 0 ? "r" : "b"}`}>System shows {qty(item.qty)} {item.unit}. Change: {diff > 0 ? "+" : ""}{qty(diff)} {item.unit}.</div> : null}
        {diff > 0 ? <Field label={`Cost of each ${item!.unit} found (LKR)`}><input className="inp" inputMode="decimal" value={cost} placeholder={item!.avgCost ? `${fmt2(item!.avgCost)}, the average cost` : "Required"}
          onChange={(e) => setCost(e.target.value.replace(/[^0-9.]/g, ""))} /></Field> : null}
        {diff < 0 && item ? <div className="muted sm">Stock missing goes out at the average cost, {fmt2(item.avgCost)} per {item.unit}.</div> : null}
        <Field label="Reason"><input className="inp" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Monthly count" /></Field>
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button><button className="btn pri" disabled={!item || diff === 0 || !reason.trim() || (needCost && cost === "") || m.isPending} onClick={() => m.mutate()}>Save adjustment</button></div>
      </div>
    </Modal>
  );
}

/** Changes the rate (average cost) of an item. The stock value moves by the difference, posted to stock count and rate changes. */
function RateChange({ item, onClose }: { item: StockRow; onClose: () => void }) {
  const qc = useQueryClient();
  const [cost, setCost] = useState(String(item.avgCost));
  const [reason, setReason] = useState("");
  const n = Number(cost);
  const delta = cost !== "" ? Math.round(item.qty * n * 100) / 100 - Math.round(item.qty * item.avgCost * 100) / 100 : 0;
  const m = useMutation({
    mutationFn: () => api.post<{ applied: boolean }>(`/api/stock-items/${item.id}/rate`, { unitCost: n, reason }),
    onSuccess: (r) => {
      refreshStores(qc); qc.invalidateQueries({ queryKey: ["stock-items"] }); qc.invalidateQueries({ queryKey: ["costing"] }); qc.invalidateQueries({ queryKey: ["stock-item-changes"] });
      toast("g", r.applied ? `Rate of ${item.name} changed.` : `New rate for ${item.name} sent to the owner for approval.`); onClose();
    },
    onError: (e) => toast("r", (e as Error).message),
  });
  return (
    <Modal title={`Change rate, ${item.name}`} onClose={onClose} width={460}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted" style={{ margin: 0 }}>The rate is the cost of one {item.unit} used for jobs from now on. Jobs already costed keep the rate they were issued at.</p>
        <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
          <Field label="Current rate"><input className="inp" value={fmt2(item.avgCost)} disabled /></Field>
          <Field label={`New rate per ${item.unit}`}><input className="inp" inputMode="decimal" autoFocus value={cost} onChange={(e) => setCost(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
        </div>
        {cost !== "" && n !== item.avgCost ? <div className={`note ${delta < 0 ? "r" : "b"}`}>{qty(item.qty)} {item.unit} in stock. Stock value {delta >= 0 ? "goes up" : "goes down"} by {fmt2(Math.abs(delta))}, shown in the accounts as a stock rate change.</div> : null}
        <Field label="Reason"><input className="inp" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="New price from the supplier" /></Field>
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={cost === "" || n === item.avgCost || !reason.trim() || m.isPending} onClick={() => m.mutate()}>Save rate</button></div>
      </div>
    </Modal>
  );
}

export function IssueToJob({ stock, onClose, jobId, atHandover }: { stock: StockRow[]; onClose: () => void; jobId?: number; atHandover?: boolean }) {
  const qc = useQueryClient();
  const [job, setJob] = useState<JobListItem | null>(null);
  const [section, setSection] = useState<WorkSection>("Painting");
  const [itemId, setItemId] = useState("");
  const [q, setQ] = useState("");
  const [note, setNote] = useState("");
  const m = useMutation({
    mutationFn: () => api.post("/api/stores/issue", { jobId: jobId ?? job!.id, section, itemId: Number(itemId), quantity: Number(q), note, atHandover: !!atHandover }),
    onSuccess: () => { refreshStores(qc); toast("g", "Issued."); onClose(); },
    onError: (e) => toast("r", (e as Error).message),
  });
  return (
    <Modal title={atHandover ? "Add material at handover" : "Issue to a job"} onClose={onClose} width={520}>
      <div style={{ display: "grid", gap: 12 }}>
        {jobId ? null : <Field label="Job"><JobPicker value={job} onChange={setJob} /></Field>}
        <Field label="Section"><select className="inp" value={section} onChange={(e) => setSection(e.target.value as WorkSection)}>{SECTIONS.map((s) => <option key={s} value={s}>{WORK_SECTION[s]}</option>)}</select></Field>
        <Field label="Item"><ItemSelect stock={stock} value={itemId} onChange={setItemId} /></Field>
        <Field label="Quantity"><input className="inp" inputMode="decimal" value={q} onChange={(e) => setQ(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
        <Field label="Note"><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={(!jobId && !job) || !itemId || !Number(q) || m.isPending} onClick={() => m.mutate()}>Issue</button></div>
      </div>
    </Modal>
  );
}

function NewItem({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ name: "", category: "Consumables" as StockCategory, unit: "pcs", reorderLevel: "", openingQty: "", openingCost: "", sellingPrice: "" });
  const [err, setErr] = useState<ApiError | null>(null);
  const m = useMutation({
    mutationFn: () => api.post("/api/stock-items", { ...f, reorderLevel: Number(f.reorderLevel || 0), isActive: true, sellingPrice: f.sellingPrice ? Number(f.sellingPrice) : null,
      openingQty: f.openingQty ? Number(f.openingQty) : null, openingCost: f.openingCost ? Number(f.openingCost) : null }),
    onSuccess: () => { refreshStores(qc); toast("g", "Item added."); onClose(); },
    onError: (e) => setErr(e as ApiError),
  });
  const s = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setF({ ...f, [k]: e.target.value });
  const badUnit = !/[A-Za-z]/.test(f.unit);
  return (
    <Modal title="New stores item" onClose={onClose} width={520}>
      <div style={{ display: "grid", gap: 12 }}>
        <Field label="Name" error={err?.field === "name" ? err.message : null}><input className="inp" value={f.name} onChange={s("name")} placeholder="Masking tape, 48 mm" /></Field>
        <div className="grid" style={{ gridTemplateColumns: "1fr 1fr 1fr", gap: 12 }}>
          <Field label="Category"><select className="inp" value={f.category} onChange={s("category")}>{CATS.map((c) => <option key={c}>{c}</option>)}</select></Field>
          <Field label="Unit" error={err?.field === "unit" ? err.message : badUnit ? "How it is counted: pcs, L, kg. Not the quantity." : null}><input className="inp" list="units" value={f.unit} onChange={s("unit")} placeholder="pcs, L, kg, rolls" /></Field>
          <Field label="Reorder at"><input className="inp" inputMode="decimal" value={f.reorderLevel} onChange={s("reorderLevel")} /></Field>
          <Field label="Opening stock (quantity)"><input className="inp" inputMode="decimal" value={f.openingQty} onChange={s("openingQty")} /></Field>
          <Field label="Cost each" error={err?.field === "openingCost" ? err.message : null}><input className="inp" inputMode="decimal" value={f.openingCost} onChange={s("openingCost")} /></Field>
          <Field label="Selling price" error={err?.field === "sellingPrice" ? err.message : null}><input className="inp" inputMode="decimal" value={f.sellingPrice} onChange={s("sellingPrice")} placeholder="Each unit" /></Field>
        </div>
        <UnitList />
        <div className="muted sm">The selling price is what a customer paying for his own work is charged for each unit used on his costing sheet.</div>
        {err && !["name", "openingCost", "sellingPrice"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button><button className="btn pri" disabled={!f.name.trim() || badUnit || !(Number(f.sellingPrice) > 0) || m.isPending} onClick={() => m.mutate()}>Add item</button></div>
      </div>
    </Modal>
  );
}

/**
 * Changes an item. The owner's change is made at once; anyone else's waits for his approval, with the reason he gives.
 */
function EditItem({ item, onClose }: { item: StockRow; onClose: () => void }) {
  const me = useMe();
  const qc = useQueryClient();
  const direct = can(me, "StoreEditsApprove");
  const [f, setF] = useState({ name: item.name, category: item.category, unit: item.unit, reorderLevel: String(item.reorderLevel), sellingPrice: item.sellingPrice != null ? String(item.sellingPrice) : "", isActive: item.isActive, reason: "" });
  const [err, setErr] = useState<ApiError | null>(null);
  const m = useMutation({
    mutationFn: () => api.put<{ id: number; applied: boolean }>(`/api/stock-items/${item.id}`, { name: f.name, category: f.category, unit: f.unit, reorderLevel: Number(f.reorderLevel || 0),
      isActive: f.isActive, openingQty: null, openingCost: null, sellingPrice: f.sellingPrice ? Number(f.sellingPrice) : null, reason: f.reason }),
    onSuccess: (r) => { refreshStores(qc); qc.invalidateQueries({ queryKey: ["stock-item-changes"] }); toast("g", r.applied ? "Item saved." : "Change sent to the owner for approval."); onClose(); },
    onError: (e) => setErr(e as ApiError),
  });
  const s = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setF({ ...f, [k]: e.target.value });
  return (
    <Modal title={`Edit ${item.name}`} onClose={onClose} width={520}>
      <div style={{ display: "grid", gap: 12 }}>
        {!direct ? <div className="note b"><Info size={17} />Your change goes to the owner. The item stays as it is until he approves it.</div> : null}
        <Field label="Name" error={err?.field === "name" ? err.message : null}><input className="inp" value={f.name} onChange={s("name")} /></Field>
        <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
          <Field label="Category"><select className="inp" value={f.category} onChange={s("category")}>{CATS.map((c) => <option key={c}>{c}</option>)}</select></Field>
          <Field label="Unit" error={err?.field === "unit" ? err.message : !/[A-Za-z]/.test(f.unit) ? "How it is counted: pcs, L, kg. Not the quantity." : null}><input className="inp" list="units" value={f.unit} onChange={s("unit")} /></Field>
          <Field label="Reorder at" error={err?.field === "reorderLevel" ? err.message : null}><input className="inp" inputMode="decimal" value={f.reorderLevel} onChange={(e) => setF({ ...f, reorderLevel: e.target.value.replace(/[^0-9.]/g, "") })} /></Field>
          <Field label="Selling price" error={err?.field === "sellingPrice" ? err.message : null}><input className="inp" inputMode="decimal" value={f.sellingPrice} placeholder="Each unit" onChange={(e) => setF({ ...f, sellingPrice: e.target.value.replace(/[^0-9.]/g, "") })} /></Field>
        </div>
        <label className="row" style={{ gap: 8 }}><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />In use</label>
        {!direct ? <Field label="Why" error={err?.field === "reason" ? err.message : null}><input className="inp" value={f.reason} onChange={s("reason")} placeholder="Price went up at the shop" /></Field> : null}
        <UnitList />
        <div className="muted sm">The rate (cost) is changed with Change rate, and the stock with a stock adjustment.</div>
        {err && !["name", "unit", "reorderLevel", "sellingPrice", "reason"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={!f.name.trim() || !/[A-Za-z]/.test(f.unit) || !(Number(f.sellingPrice) > 0) || m.isPending} onClick={() => m.mutate()}>{direct ? "Save" : "Send for approval"}</button></div>
      </div>
    </Modal>
  );
}

/** Item changes waiting for the owner. */
function ItemChanges() {
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ["stock-item-changes"], queryFn: () => api.get<ItemChangeRow[]>("/api/stock-item-changes") });
  const act = useMutation({
    mutationFn: ({ id, ok }: { id: number; ok: boolean }) => api.post(`/api/stock-item-changes/${id}/${ok ? "approve" : "reject"}`, { note: "" }),
    onSuccess: (_, v) => { refreshStores(qc); qc.invalidateQueries({ queryKey: ["stock-item-changes"] }); qc.invalidateQueries({ queryKey: ["costing"] }); toast("g", v.ok ? "Change approved. The item is updated." : "Change turned down."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const rows = list.data ?? [];
  if (!rows.length) return null;
  const diff = (r: ItemChangeRow) => r.newCost != null ? `rate to ${fmt2(r.newCost)} (was ${fmt2(r.wasCost ?? 0)}). The stock on hand is revalued when you approve` : [
    r.name !== r.wasName ? `name to ${r.name}` : "",
    r.category !== r.wasCategory ? `category to ${r.category}` : "",
    r.unit !== r.wasUnit ? `unit to ${r.unit}` : "",
    r.reorderLevel !== r.wasReorderLevel ? `reorder at ${qty(r.reorderLevel)} (was ${qty(r.wasReorderLevel)})` : "",
    r.sellingPrice !== r.wasSellingPrice ? `selling price ${r.sellingPrice != null ? fmt2(r.sellingPrice) : "none"} (was ${r.wasSellingPrice != null ? fmt2(r.wasSellingPrice) : "none"})` : "",
    r.isActive !== r.wasActive ? (r.isActive ? "back in use" : "no longer in use") : "",
  ].filter(Boolean).join(", ");
  return (
    <div className="panel">
      <div className="hd"><h3>Item changes to approve</h3><div className="r"><Chip kind="a">{rows.length}</Chip></div></div>
      {rows.map((r) => (
        <div key={r.id} className="lrow"><div><b>{r.item}</b><div className="sm">Change {diff(r)}</div>
          <div className="muted sm">{r.requestedBy}{r.reason ? `: "${r.reason}"` : ""}</div></div>
          <div className="row" style={{ gap: 6 }}><button className="btn sm" disabled={act.isPending} onClick={() => act.mutate({ id: r.id, ok: false })}>Turn down</button>
            <button className="btn sm pri" disabled={act.isPending} onClick={() => act.mutate({ id: r.id, ok: true })}><Check size={15} />Approve</button></div></div>))}
    </div>
  );
}

const PARTS: [CostSheetPart, string][] = [["Paint", "Paint section"], ["Denting", "Denting section"], ["InsuranceConsumables", "Insurance other consumable cost (50%)"]];
const KIND: Record<CostRowKind, string> = { Stock: "Stores item", Paint: "Paint (colour code, grams)", Charge: "Outside charge" };
type RowDraft = Omit<CostRow, "stockItemName" | "unit" | "sortOrder" | "id"> & { id: number | null; key: string };

/** The printed rows of the costing sheet, kept in the same order as the garage's paper. */
export function CostSheetRowsEditor({ onClose }: { onClose: () => void }) {
  const me = useMe();
  const qc = useQueryClient();
  const rows = useQuery({ queryKey: ["cost-sheet-rows"], queryFn: () => api.get<CostRow[]>("/api/settings/cost-sheet-rows") });
  const stock = useQuery({ queryKey: ["stock-items"], queryFn: () => api.get<StockRow[]>("/api/stock-items") });
  const [draft, setDraft] = useState<RowDraft[] | null>(null);
  const list = draft ?? (rows.data ?? []).map((r) => ({ id: r.id, key: String(r.id), part: r.part, label: r.label, detail: r.detail, kind: r.kind, stockItemId: r.stockItemId, isActive: r.isActive }));
  const set = (next: RowDraft[]) => setDraft(next);
  const upd = (key: string, patch: Partial<RowDraft>) => set(list.map((r) => (r.key === key ? { ...r, ...patch } : r)));
  const move = (key: string, dir: -1 | 1) => {
    const r = list.find((x) => x.key === key)!;
    const same = list.filter((x) => x.part === r.part);
    const i = same.indexOf(r), j = i + dir;
    if (j < 0 || j >= same.length) return;
    const other = same[j];
    set(list.map((x) => (x.key === r.key ? other : x.key === other.key ? r : x)));
  };
  const save = useMutation({
    mutationFn: () => api.put<CostRow[]>("/api/settings/cost-sheet-rows", list.map(({ key: _k, ...r }) => r)),
    onSuccess: (d) => { qc.setQueryData(["cost-sheet-rows"], d); qc.invalidateQueries({ queryKey: ["costing"] }); setDraft(null); toast("g", "Costing sheet rows saved."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const make = useMutation({
    mutationFn: () => api.post<{ made: number }>("/api/settings/cost-sheet-rows/make-stock-items"),
    onSuccess: (r) => { setDraft(null); for (const k of ["cost-sheet-rows", "stock-items", "stores", "costing"]) qc.invalidateQueries({ queryKey: [k] }); toast("g", r.made ? `${r.made} stores items made and linked. Record their stock with Goods received.` : "Rows linked to existing stores items."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const unlinked = list.filter((r) => r.kind === "Stock" && r.isActive && !r.stockItemId).length;
  return (
    <Modal title="Costing sheet rows" onClose={onClose} width={980}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted" style={{ margin: 0 }}>These are the rows printed on the costing sheet, in the same order as the paper. Link each one to its stores item so the front desk only types the quantity and the cost comes from stores. A row already used on a job is switched off instead of removed.</p>
        {unlinked ? <div className="note a"><Info size={18} /><div style={{ flex: 1 }}>{unlinked} {unlinked === 1 ? "row is" : "rows are"} not linked to a stores item yet.</div>
          {can(me, "StoresEdit") ? <button className="btn sm" disabled={!!draft || make.isPending} title={draft ? "Save your changes first" : undefined} onClick={() => make.mutate()}>Make stores items for them</button> : null}</div> : null}
        <div style={{ maxHeight: "58vh", overflow: "auto", border: "1px solid var(--line)", borderRadius: 12 }}>
          <table className="t compact">
            <thead><tr><th>Row</th><th style={{ width: 110 }}>Size or grit</th><th style={{ width: 190 }}>Kind</th><th>Stores item</th><th style={{ width: 70 }}>On sheet</th><th style={{ width: 110 }} /></tr></thead>
            <tbody>{PARTS.map(([p, name]) => (
              <Fragment key={p}>
                <tr className="sec"><td colSpan={6}>{name}</td></tr>
                {list.filter((r) => r.part === p).map((r) => (
                  <tr key={r.key} style={r.isActive ? undefined : { opacity: 0.55 }}>
                    <td><input className="cell-in" aria-label="Row name" value={r.label} onChange={(e) => upd(r.key, { label: e.target.value })} /></td>
                    <td><input className="cell-in" aria-label="Size or grit" value={r.detail} onChange={(e) => upd(r.key, { detail: e.target.value })} /></td>
                    <td><select className="cell-in" aria-label="Kind" value={r.kind} onChange={(e) => upd(r.key, { kind: e.target.value as CostRowKind })}>{(Object.keys(KIND) as CostRowKind[]).map((k) => <option key={k} value={k}>{KIND[k]}</option>)}</select></td>
                    <td>{r.kind === "Stock" ? <select className={`cell-in${r.stockItemId ? "" : " bad"}`} aria-label="Stores item" value={r.stockItemId ?? ""} onChange={(e) => upd(r.key, { stockItemId: e.target.value ? Number(e.target.value) : null })}>
                      <option value="">Not linked</option>{stock.data?.filter((s) => s.isActive || s.id === r.stockItemId).map((s) => <option key={s.id} value={s.id}>{s.name} ({s.unit})</option>)}</select>
                      : <span className="muted sm">{r.kind === "Paint" ? "Priced from the paint formula of the code written" : "Amount written, with the shop and bill"}</span>}</td>
                    <td><input type="checkbox" aria-label="Printed on the sheet" checked={r.isActive} onChange={(e) => upd(r.key, { isActive: e.target.checked })} /></td>
                    <td className="r"><div className="row" style={{ gap: 2, justifyContent: "flex-end" }}>
                      <button className="btn sm ghost" aria-label="Move up" onClick={() => move(r.key, -1)}><ArrowUp size={14} /></button>
                      <button className="btn sm ghost" aria-label="Move down" onClick={() => move(r.key, 1)}><ArrowDown size={14} /></button>
                      <button className="btn sm ghost" aria-label="Remove row" onClick={() => set(list.filter((x) => x.key !== r.key))}><Trash2 size={14} /></button></div></td>
                  </tr>
                ))}
                <tr><td colSpan={6}><button className="linkbtn" onClick={() => set([...list, { id: null, key: crypto.randomUUID(), part: p, label: "", detail: "", kind: "Stock", stockItemId: null, isActive: true }])}><Plus size={14} /> Add a row to {name.toLowerCase()}</button></td></tr>
              </Fragment>
            ))}</tbody>
          </table>
        </div>
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Close</button>
          <button className="btn pri" disabled={!draft || save.isPending || list.some((r) => !r.label.trim())} onClick={() => save.mutate()}>Save rows</button></div>
      </div>
    </Modal>
  );
}

/** Stock on the shelves when the garage starts: quantity and the cost of each unit, for items with no stock history yet. */
function OpeningStock({ stock, onClose }: { stock: StockRow[]; onClose: () => void }) {
  const qc = useQueryClient();
  const items = stock.filter((x) => x.isActive && x.qty === 0 && x.avgCost === 0);
  const [rows, setRows] = useState<Record<number, { q: string; c: string }>>({});
  const filled = items.filter((i) => Number(rows[i.id]?.q) > 0);
  const missingCost = filled.some((i) => rows[i.id]?.c === undefined || rows[i.id]?.c === "");
  const total = filled.reduce((a, i) => a + Number(rows[i.id].q) * Number(rows[i.id].c || 0), 0);
  const m = useMutation({
    mutationFn: () => api.post("/api/stores/opening-stock", { lines: filled.map((i) => ({ itemId: i.id, quantity: Number(rows[i.id].q), unitCost: Number(rows[i.id].c) })) }),
    onSuccess: () => { refreshStores(qc); qc.invalidateQueries({ queryKey: ["stock-items"] }); qc.invalidateQueries({ queryKey: ["costing"] }); toast("g", `Opening stock saved for ${filled.length} item${filled.length === 1 ? "" : "s"}.`); onClose(); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const set = (id: number, patch: Partial<{ q: string; c: string }>) => setRows({ ...rows, [id]: { q: rows[id]?.q ?? "", c: rows[id]?.c ?? "", ...patch } });
  return (
    <Modal title="Opening stock" onClose={onClose} width={720}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted" style={{ margin: 0 }}>Count what is on the shelves and enter the cost of each unit. This is done once for each item, before it is used. After that, stock comes in through Goods received and counts are corrected with a stock adjustment.</p>
        <div style={{ maxHeight: "55vh", overflow: "auto", border: "1px solid var(--line)", borderRadius: 12 }}>
          <table className="t compact">
            <thead><tr><th>Item</th><th className="r" style={{ width: 130 }}>Quantity</th><th className="r" style={{ width: 150 }}>Cost of each (LKR)</th><th className="r" style={{ width: 120 }}>Value</th></tr></thead>
            <tbody>{items.map((i) => (
              <tr key={i.id}><td><b>{i.name}</b> <span className="muted sm">{i.unit}</span></td>
                <td className="r"><input className="cell-in num" inputMode="decimal" aria-label={`${i.name} quantity`} value={rows[i.id]?.q ?? ""} onChange={(e) => set(i.id, { q: e.target.value.replace(/[^0-9.]/g, "") })} /></td>
                <td className="r"><input className={`cell-in num${Number(rows[i.id]?.q) > 0 && !rows[i.id]?.c ? " bad" : ""}`} inputMode="decimal" aria-label={`${i.name} cost of each`} value={rows[i.id]?.c ?? ""} onChange={(e) => set(i.id, { c: e.target.value.replace(/[^0-9.]/g, "") })} /></td>
                <td className="r">{Number(rows[i.id]?.q) > 0 ? fmt2(Number(rows[i.id].q) * Number(rows[i.id].c || 0)) : ""}</td></tr>
            ))}</tbody>
          </table>
        </div>
        <div className="row"><span className="muted">{filled.length} item{filled.length === 1 ? "" : "s"}, value <b>{fmt2(total)}</b></span><span style={{ flex: 1 }} />
          <button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={filled.length === 0 || missingCost || m.isPending} onClick={() => m.mutate()}>Save opening stock</button></div>
      </div>
    </Modal>
  );
}

/** Common ways stores items are counted, offered while typing the unit. */
function UnitList() {
  return <datalist id="units">{["pcs", "L", "ml", "kg", "g", "m", "rolls", "sheets", "sets", "pairs", "bottles", "tins", "boxes", "packets"].map((u) => <option key={u} value={u} />)}</datalist>;
}
