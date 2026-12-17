import { useState } from "react";
import { SuggestInput } from "../Suggest";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "react-router-dom";
import { Plus, Recycle, RotateCcw } from "lucide-react";
import { api, ApiError } from "../api";
import type { JobListItem, SalvageRow, SalvageView } from "../types";
import { Chip, Field, Modal, fmt, fmtDate, toast, todayIso } from "../ui";
import { JobPicker } from "./Stores";

const STATE = { InStock: ["In the yard", "b"], Sold: ["Sold", "g"], Scrapped: ["Scrapped", "n"] } as const;

/**
 * Old parts kept after repairs. Some sell and some don't, so each is kept, sold or scrapped. A sale is the garage's own
 * income, never the job's. With a job, only that job's parts are listed and new ones are added to it.
 */
export function SalvagePanel({ job }: { job?: { id: number; jobNo: string } }) {
  const qc = useQueryClient();
  const [all, setAll] = useState(false);
  const [adding, setAdding] = useState(false);
  const [act, setAct] = useState<{ row: SalvageRow; kind: "sell" | "scrap" | "undo" } | null>(null);
  const key = ["salvage", job?.id ?? (all ? "all" : "recent")];
  const q = useQuery({ queryKey: key, queryFn: () => api.get<SalvageView>(`/api/salvage?${job ? `jobId=${job.id}` : all ? "all=true" : ""}`) });
  const v = q.data;
  if (q.error) return null;
  if (!v) return <div className="panel"><div className="loading">Loading...</div></div>;
  if (job && v.items.length === 0 && !v.canAdd) return null;
  const refresh = () => qc.invalidateQueries({ queryKey: ["salvage"] });

  return (
    <div className="panel">
      <div className="hd"><h3><Recycle size={17} style={{ verticalAlign: -3, marginRight: 6 }} />Salvage{job ? " from this job" : ""}</h3>
        <div className="r row" style={{ gap: 10 }}>
          {job ? null : <span className="muted sm">{v.inStock} in the yard, {fmt(v.soldThisMonth)} sold this month</span>}
          {job ? null : <label className="row muted sm" style={{ gap: 6 }}><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />Show all</label>}
          {v.canAdd ? <button className="btn sm" onClick={() => setAdding(true)}><Plus size={15} />Add a part</button> : null}
        </div></div>
      {v.items.length === 0 ? <div className="empty">{job ? "No old parts kept from this job." : "Nothing in the salvage yard."}</div> : (
        <div className="tw"><table className="t compact">
          <thead><tr><th>Part</th>{job ? null : <th>From</th>}<th>State</th><th className="r">Sold for</th><th /></tr></thead>
          <tbody>{v.items.map((r) => (
            <tr key={r.id}>
              <td><b>{r.description}</b>{r.note ? <div className="muted sm">{r.note}</div> : null}</td>
              {job ? null : <td>{r.jobId ? <Link to={`/jobs/${r.jobId}`}>{r.jobNo}</Link> : <span className="muted">No job</span>}<div className="muted sm">{r.vehicle}</div></td>}
              <td><Chip kind={STATE[r.status][1]}>{STATE[r.status][0]}</Chip>{r.closedOn ? <div className="muted sm">{fmtDate(r.closedOn)}{r.buyer ? `, ${r.buyer}` : ""}{r.closeNote ? `, ${r.closeNote}` : ""}</div> : null}</td>
              <td className="r">{r.salePrice != null ? <><b>{fmt(r.salePrice)}</b><div className="muted sm">{r.paidBy === "Bank" ? "Bank" : "Cash"}</div></> : ""}</td>
              <td className="r" style={{ whiteSpace: "nowrap" }}>
                {r.status === "InStock" && v.canSell ? <button className="btn sm pri" onClick={() => setAct({ row: r, kind: "sell" })}>Sold</button> : null}
                {r.status === "InStock" && v.canAdd ? <button className="btn sm" style={{ marginLeft: 6 }} onClick={() => setAct({ row: r, kind: "scrap" })}>Scrap</button> : null}
                {r.status !== "InStock" && v.canUndo ? <button className="btn sm ghost" aria-label="Put back in the yard" title="Put back in the yard" onClick={() => setAct({ row: r, kind: "undo" })}><RotateCcw size={14} /></button> : null}
              </td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
      {adding ? <AddSalvage job={job} onClose={() => setAdding(false)} onDone={refresh} /> : null}
      {act ? <SalvageAction row={act.row} kind={act.kind} onClose={() => setAct(null)} onDone={refresh} /> : null}
    </div>
  );
}

function AddSalvage({ job, onClose, onDone }: { job?: { id: number; jobNo: string }; onClose: () => void; onDone: () => void }) {
  const [picked, setPicked] = useState<JobListItem | null>(null);
  const [description, setDescription] = useState("");
  const [note, setNote] = useState("");
  const [err, setErr] = useState<ApiError | null>(null);
  const m = useMutation({
    mutationFn: () => api.post("/api/salvage", { description, jobId: job?.id ?? picked?.id ?? null, lineId: null, note }),
    onSuccess: () => { toast("g", "Added to the salvage yard."); onDone(); onClose(); },
    onError: (e) => setErr(e as ApiError),
  });
  return (
    <Modal title="Keep an old part" onClose={onClose} width={480}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted" style={{ margin: 0 }}>A part taken off a vehicle and kept to sell or scrap later, such as a replaced bumper or lamp.</p>
        {job ? <div className="muted">From job <b>{job.jobNo}</b></div> : <Field label="From the job (optional)"><JobPicker value={picked} onChange={setPicked} /></Field>}
        <Field label="What the part is" error={err?.field === "description" ? err.message : null}><SuggestInput field="salvage.description" className="inp" autoFocus value={description} onChange={setDescription} placeholder="Front bumper, Toyota Axio" /></Field>
        <Field label="Condition or note"><input className="inp" value={note} onChange={(e) => setNote(e.target.value)} placeholder="Cracked on the left, brackets fine" /></Field>
        {err && err.field !== "description" ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={!description.trim() || m.isPending} onClick={() => m.mutate()}>Add to salvage</button></div>
      </div>
    </Modal>
  );
}

function SalvageAction({ row, kind, onClose, onDone }: { row: SalvageRow; kind: "sell" | "scrap" | "undo"; onClose: () => void; onDone: () => void }) {
  const qc = useQueryClient();
  const [price, setPrice] = useState("");
  const [buyer, setBuyer] = useState("");
  const [paidBy, setPaidBy] = useState<"Cash" | "Bank">("Cash");
  const [date, setDate] = useState(todayIso());
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const m = useMutation({
    mutationFn: () => kind === "sell"
      ? api.post(`/api/salvage/${row.id}/sell`, { version: row.version, price: Number(price), buyer, paidBy, date })
      : api.post(`/api/salvage/${row.id}/${kind}`, { version: row.version, note }),
    onSuccess: () => {
      for (const k of ["finance", "activity", "home"]) qc.invalidateQueries({ queryKey: [k] });
      toast("g", kind === "sell" ? "Sale recorded as the garage's income." : kind === "scrap" ? "Marked as scrapped." : "Back in the yard.");
      onDone(); onClose();
    },
    onError: (e) => setErr((e as Error).message),
  });
  const title = kind === "sell" ? `Sold: ${row.description}` : kind === "scrap" ? `Scrap: ${row.description}` : `Put back: ${row.description}`;
  return (
    <Modal title={title} onClose={onClose} width={460}>
      <div style={{ display: "grid", gap: 12 }}>
        {kind === "sell" ? <>
          <p className="muted" style={{ margin: 0 }}>Recorded as the garage's own income, not the job's.</p>
          <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
            <Field label="Sold for"><input className="inp" inputMode="decimal" autoFocus value={price} onChange={(e) => setPrice(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
            <Field label="Date"><input className="inp" type="date" max={todayIso()} value={date} onChange={(e) => setDate(e.target.value)} /></Field>
          </div>
          <Field label="Buyer"><SuggestInput field="salvage.buyer" className="inp" value={buyer} onChange={setBuyer} placeholder="Name or shop" /></Field>
          <Field label="Paid"><div className="seg" style={{ display: "flex" }}>{(["Cash", "Bank"] as const).map((x) => <button key={x} style={{ flex: 1 }} className={paidBy === x ? "on" : ""} onClick={() => setPaidBy(x)}>{x === "Bank" ? "Bank transfer" : "Cash"}</button>)}</div></Field>
        </> : <Field label={kind === "undo" ? "Why it goes back to the yard" : "Note (optional)"}>
          <input className="inp" autoFocus value={note} onChange={(e) => setNote(e.target.value)} placeholder={kind === "undo" ? "Buyer returned it" : "Too badly damaged to sell"} /></Field>}
        {kind === "undo" && row.status === "Sold" ? <div className="note a">The sale of {fmt(row.salePrice)} is reversed in the books.</div> : null}
        {err ? <div className="note r">{err}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={m.isPending || (kind === "sell" && !(Number(price) > 0)) || (kind === "undo" && !note.trim())} onClick={() => m.mutate()}>
            {kind === "sell" ? "Record the sale" : kind === "scrap" ? "Mark as scrapped" : "Put back"}</button></div>
      </div>
    </Modal>
  );
}

