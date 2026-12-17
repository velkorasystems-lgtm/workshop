import { useEffect, useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Plus, Trash2 } from "lucide-react";
import { api, ApiError } from "../api";
import type { RepaintSheetView, StockRow } from "../types";
import { Field, fmt, fmt2, fmtDateTime, toast } from "../ui";

const num = (v: string) => v.replace(/[^0-9.]/g, "");

/**
 * The repaint costing sheet. The accountant types what the repaint used; saving takes it out of stores (and puts back
 * anything counted too high). Then the workshop manager or owner decides what the first job's painters bear.
 */
export function RepaintSheetPanel({ jobId }: { jobId: number }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ["repaint-sheet", jobId], queryFn: () => api.get<RepaintSheetView>(`/api/jobs/${jobId}/repaint-sheet`) });
  const stock = useQuery({ queryKey: ["stock-items"], queryFn: () => api.get<StockRow[]>("/api/stock-items"), enabled: !!q.data?.canSave });
  const [rows, setRows] = useState<{ itemId: string; qty: string }[]>([]);
  const [note, setNote] = useState("");
  const [amount, setAmount] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const v = q.data;
  useEffect(() => {
    if (!v) return;
    setRows(v.lines.map((l) => ({ itemId: String(l.itemId), qty: String(l.quantity) })));
    setNote(v.note);
    setAmount(v.deduction != null ? String(v.deduction) : String(v.materialCost));
  }, [v?.version, v?.savedAt, v?.decidedAt]); // eslint-disable-line react-hooks/exhaustive-deps
  const items = useMemo(() => new Map((stock.data ?? []).map((i) => [String(i.id), i])), [stock.data]);
  const refresh = (d: RepaintSheetView) => {
    qc.setQueryData(["repaint-sheet", jobId], d);
    for (const k of ["repaints", "job", "stock-items", "stores", "activity"]) qc.invalidateQueries({ queryKey: [k] });
  };
  const save = useMutation({
    mutationFn: () => api.put<RepaintSheetView>(`/api/jobs/${jobId}/repaint-sheet`, {
      version: v?.version ?? null, note, items: rows.filter((r) => r.itemId).map((r) => ({ itemId: Number(r.itemId), quantity: Number(r.qty) || 0 })),
    }),
    onSuccess: (d) => { refresh(d); setErr(null); toast("g", "Saved. The stock is updated."); },
    onError: (e) => setErr((e as ApiError).message),
  });
  const decide = useMutation({
    mutationFn: () => api.post<RepaintSheetView>(`/api/jobs/${jobId}/repaint-sheet/decide`, { version: v!.version, amount: Number(amount) || 0 }),
    onSuccess: (d) => { refresh(d); setErr(null); toast("g", "Decided. It comes off the painters' pay."); },
    onError: (e) => setErr((e as ApiError).message),
  });
  const writeOff = useMutation({
    mutationFn: () => api.post<RepaintSheetView>(`/api/jobs/${jobId}/repaint-sheet/write-off`, { version: v!.version }),
    onSuccess: (d) => { refresh(d); toast("g", "The rest is let off."); },
    onError: (e) => toast("r", (e as Error).message),
  });
  if (q.isLoading) return <div className="loading">Loading...</div>;
  if (!v) return <div className="note r">{(q.error as Error)?.message ?? "Not found."}</div>;

  const edit = v.canSave;
  const typed = rows.reduce((a, r) => a + (Number(r.qty) || 0) * (items.get(r.itemId)?.avgCost ?? v.lines.find((l) => String(l.itemId) === r.itemId)?.avgCost ?? 0), 0);
  const mixed = v.mixed.reduce((a, m) => a + m.value, 0);
  const estimate = edit ? Math.round((typed + mixed) * 100) / 100 : v.materialCost;
  const amt = Number(amount) || 0;
  const totalShare = v.painters.reduce((a, p) => a + p.sharePercent, 0) || 100;

  return (
    <div style={{ display: "grid", gap: 16 }}>
      <div className="subbar"><span className="muted">The painter is not paid for a repaint. The accountant enters what it used; the workshop manager or owner decides what the painters of {v.originalJobNo || "the first job"} bear.</span></div>
      <div className="steps-mini">
        <span className={v.savedAt ? "done" : "now"}>1. Sheet entered{v.savedAt ? `, ${fmtDateTime(v.savedAt)}, ${v.savedBy}` : ""}</span>
        <span className={v.decidedAt ? "done" : v.savedAt ? "now" : ""}>2. Painters' share decided{v.decidedAt ? `, ${fmtDateTime(v.decidedAt)}, ${v.decidedBy}` : ""}</span>
      </div>
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1.45fr) minmax(0,1fr)", alignItems: "start" }}>
        <div className="panel">
          <div className="hd"><h3>Repaint costing sheet</h3><div className="r muted sm">{edit ? "Saving takes the items out of stores" : v.decidedAt ? "Closed" : "Entered by the accountant"}</div></div>
          <div className="tw"><table className="t">
            <thead><tr><th>Item</th><th className="r" style={{ width: 130 }}>Used</th><th className="r" style={{ width: 110 }}>Rate</th><th className="r" style={{ width: 120 }}>Amount</th>{edit ? <th style={{ width: 44 }} /> : null}</tr></thead>
            <tbody>
              {rows.length === 0 && !edit ? <tr><td colSpan={4} className="muted">Nothing entered yet.</td></tr> : null}
              {rows.map((r, i) => {
                const it = items.get(r.itemId);
                const line = v.lines.find((l) => String(l.itemId) === r.itemId);
                const rate = it?.avgCost ?? line?.avgCost ?? 0;
                return (
                  <tr key={i}>
                    <td>{edit && !line ? <select className="cell-in" aria-label="Item" value={r.itemId} onChange={(e) => setRows(rows.map((x, k) => (k === i ? { ...x, itemId: e.target.value } : x)))}>
                      <option value="">Choose an item</option>
                      {(stock.data ?? []).filter((s) => s.isActive && (s.category === "Paint" || s.category === "Consumables" || s.category === "Other") && (s.id === Number(r.itemId) || !rows.some((y) => y.itemId === String(s.id))))
                        .map((s) => <option key={s.id} value={s.id}>{s.name} ({fmt(s.qty)} {s.unit} in stock)</option>)}
                    </select> : <><b>{line?.name ?? it?.name}</b> <span className="muted sm">{line?.unit ?? it?.unit}</span></>}</td>
                    <td className="r">{edit ? <input className="cell-in num" inputMode="decimal" aria-label="Quantity used" value={r.qty} onChange={(e) => setRows(rows.map((x, k) => (k === i ? { ...x, qty: num(e.target.value) } : x)))} /> : fmt(Number(r.qty))}</td>
                    <td className="r muted">{fmt2(rate)}</td>
                    <td className="r">{edit ? fmt2((Number(r.qty) || 0) * rate) : fmt2(line?.value ?? 0)}</td>
                    {edit ? <td>{line ? null : <button className="btn sm ghost" aria-label="Remove line" onClick={() => setRows(rows.filter((_, k) => k !== i))}><Trash2 size={14} /></button>}</td> : null}
                  </tr>
                );
              })}
              {edit ? <tr><td colSpan={5}><button className="linkbtn" onClick={() => setRows([...rows, { itemId: "", qty: "" }])}><Plus size={14} />Add an item</button></td></tr> : null}
              {v.mixed.length ? <tr className="sheet-part"><td colSpan={edit ? 5 : 4}>Paint mixed for this repaint</td></tr> : null}
              {v.mixed.map((m) => <tr key={m.colourCode}><td><b>{m.colourCode}</b> <span className="muted sm">{m.colourName}</span></td><td className="r">{fmt(m.grams)} g</td><td /><td className="r">{fmt2(m.value)}</td>{edit ? <td /> : null}</tr>)}
            </tbody>
            <tfoot><tr><td colSpan={3}><b>Material cost</b>{edit ? <span className="muted sm"> at today's stores rates</span> : null}</td><td className="r"><b>{fmt2(estimate)}</b></td>{edit ? <td /> : null}</tr></tfoot>
          </table></div>
          {edit ? <div style={{ padding: "0 16px 16px", display: "grid", gap: 10 }}>
            <p className="muted sm" style={{ margin: 0 }}>Type the quantity used in all for each item. Items stores already issued are listed; set one to 0 to send it back. Paint is mixed on the Paint mixing page.</p>
            <input className="inp" placeholder="Note, for example what was redone" value={note} onChange={(e) => setNote(e.target.value)} />
            {err && !v.savedAt ? <div className="note r">{err}</div> : null}
            <div className="row"><span style={{ flex: 1 }} /><button className="btn pri" disabled={save.isPending || rows.some((r) => !r.itemId)} onClick={() => save.mutate()}>Save the sheet</button></div>
          </div> : null}
        </div>

        <div className="panel">
          <div className="hd"><h3>What the painters bear</h3><div className="r muted sm">Decided by the workshop manager or owner</div></div>
          <div style={{ padding: "6px 16px 16px", display: "grid", gap: 12 }}>
            {v.painters.length === 0 ? <div className="note a">Nobody is on the painting section of {v.originalJobNo}. Put the painter on its work order first.</div> : null}
            <table className="t compact">
              <thead><tr><th>Painter on {v.originalJobNo}</th><th className="r">Share</th><th className="r">Bears</th>{v.decidedAt ? <th className="r">Taken so far</th> : null}</tr></thead>
              <tbody>{v.painters.map((p) => {
                const share = v.decidedAt ? p.amount ?? 0 : Math.round(amt * p.sharePercent / totalShare * 100) / 100;
                return <tr key={p.employeeId}><td><b>{p.name}</b>{p.writtenOff ? <div className="muted sm">Rest let off</div> : null}</td><td className="r">{fmt(p.sharePercent)}%</td>
                  <td className="r">{fmt2(share)}</td>{v.decidedAt ? <td className="r">{fmt2(p.recovered)}</td> : null}</tr>;
              })}</tbody>
            </table>
            {v.canDecide ? <>
              <Field label={`Amount the painters bear, from 0 to ${fmt2(v.materialCost)}`}>
                <input className="inp" inputMode="decimal" value={amount} onChange={(e) => setAmount(num(e.target.value))} /></Field>
              <div className="row" style={{ gap: 8 }}>
                <button className="btn sm" onClick={() => setAmount(String(v.materialCost))}>All of it</button>
                <button className="btn sm" onClick={() => setAmount(String(Math.round(v.materialCost / 2 * 100) / 100))}>Half</button>
                <button className="btn sm" onClick={() => setAmount("0")}>Nothing</button>
              </div>
              <p className="muted sm" style={{ margin: 0 }}>It comes off what each painter is owed now. Whatever is left comes off his next pay. Once decided, the sheet is closed.</p>
              {err && v.savedAt ? <div className="note r">{err}</div> : null}
              <button className="btn pri" disabled={decide.isPending || amt < 0 || amt > v.materialCost} onClick={() => decide.mutate()}>Decide: painters bear {fmt2(amt)}</button>
            </> : v.decidedAt ? (
              <div className="note b">Painters bear {fmt2(v.deduction ?? 0)} of {fmt2(v.materialCost)}. The garage bears {fmt2(v.materialCost - (v.deduction ?? 0))}.</div>
            ) : <div className="muted sm">{v.savedAt ? "Waiting for the workshop manager or the owner." : "Decided after the accountant enters the sheet."}</div>}
            {v.canWriteOff ? <button className="btn sm" disabled={writeOff.isPending} onClick={() => { if (confirm("Let off what is still to come from the painters on this repaint?")) writeOff.mutate(); }}>Let off the rest</button> : null}
          </div>
        </div>
      </div>
    </div>
  );
}
