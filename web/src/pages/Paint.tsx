import { useEffect, useRef, useState } from "react";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Check, Info, Search, Settings2, Tag, Upload } from "lucide-react";
import { api, ApiError } from "../api";
import type { BaseRow, FormulaHit, JobListItem, MachineRow, MixPreview } from "../types";
import { Crumbs, Field, Modal, can, fmt, fmt2, fmtDate, toast, useMe } from "../ui";
import { JobPicker } from "./Stores";

export function PaintPage({ jobId, atHandover, onDone }: { jobId?: number; atHandover?: boolean; onDone?: () => void } = {}) {
  const me = useMe();
  const qc = useQueryClient();
  const machines = useQuery({ queryKey: ["paint-machines"], queryFn: () => api.get<MachineRow[]>("/api/paint/machines") });
  const [machineId, setMachineId] = useState<number | null>(null);
  const [job, setJob] = useState<JobListItem | null>(null);
  const [q, setQ] = useState("");
  const [formula, setFormula] = useState<FormulaHit | null>(null);
  const [grams, setGrams] = useState("");
  const [modal, setModal] = useState<"" | "import" | "prices" | "setup">("");
  useEffect(() => { if (machineId == null && machines.data?.length) setMachineId(machines.data.find((m) => m.isActive)?.id ?? machines.data[0].id); }, [machines.data, machineId]);
  const hits = useQuery({
    queryKey: ["formulas", machineId, q], enabled: !!machineId && q.trim().length >= 1 && !formula, placeholderData: keepPreviousData,
    queryFn: () => api.get<FormulaHit[]>(`/api/paint/machines/${machineId}/formulas?q=${encodeURIComponent(q.trim())}`),
  });
  const g = Number(grams);
  const preview = useQuery({
    queryKey: ["mix-preview", formula?.id, g], enabled: !!formula && g > 0,
    queryFn: () => api.get<MixPreview>(`/api/paint/formulas/${formula!.id}/preview?grams=${g}`),
  });
  const bases = useQuery({ queryKey: ["paint-bases", machineId], enabled: !!machineId, queryFn: () => api.get<BaseRow[]>(`/api/paint/machines/${machineId}/bases`) });
  const record = useMutation({
    mutationFn: () => api.post("/api/paint/mixes", { jobId: jobId ?? job!.id, formulaId: formula!.id, grams: g, atHandover: !!atHandover }),
    onSuccess: () => {
      for (const k of ["paint-bases", "stores", "costing", "activity"]) qc.invalidateQueries({ queryKey: [k] });
      toast("g", `Mix recorded: ${formula!.colourCode}, ${g} g, ${fmt2(preview.data?.total)}.`);
      setGrams(""); setFormula(null); setQ("");
      onDone?.();
    },
    onError: (e) => toast("r", (e as Error).message),
  });
  const p = preview.data;
  const edit = can(me, "PaintEdit");
  const machine = machines.data?.find((m) => m.id === machineId);
  const embedded = jobId != null;

  return (
    <>
      {embedded ? null : <div className="ph">
        <div><Crumbs items={[["Stores", "/stores"], ["Paint mixing"]]} /><h1>Paint mixing</h1><p>Enter the colour code and grams. The cost comes from the formula and today's base paint prices.</p></div>
        {edit ? <div className="acts">
          <button className="btn" onClick={() => setModal("setup")}><Settings2 size={17} />Machines and bases</button>
          <button className="btn" disabled={!machineId} onClick={() => setModal("import")}><Upload size={17} />Import formulas (Excel)</button>
          <button className="btn" disabled={!bases.data?.length} onClick={() => setModal("prices")}><Tag size={17} />Update base prices</button>
        </div> : null}
      </div>}
      {machines.data?.length === 0 ? <div className="panel empty">No paint machine set up yet. {edit ? "Use Machines and bases to add one, then import the formulas." : "The store keeper sets them up."}</div> : (
        <div className="grid" style={{ gridTemplateColumns: embedded ? "minmax(0,1fr)" : "minmax(0,1fr) 400px", alignItems: "start" }}>
          <div style={{ display: "grid", gap: 16 }}>
            <div className="panel" style={{ padding: 20, display: "grid", gap: 12 }}>
              <div className="grid" style={{ gridTemplateColumns: embedded ? "0.9fr 1.6fr 0.7fr" : "1.25fr 0.8fr 1.6fr 0.7fr", gap: 14 }}>
                {embedded ? null : <Field label="Job"><JobPicker value={job} onChange={setJob} /></Field>}
                <Field label="Machine"><select className="inp" value={machineId ?? ""} onChange={(e) => { setMachineId(Number(e.target.value)); setFormula(null); }}>
                  {machines.data?.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}</select></Field>
                <Field label="Colour code">
                  {formula ? <div className="inp focus row" style={{ justifyContent: "space-between" }}><span className="ellipsis"><b>{formula.colourCode}</b> {formula.name}{formula.variant ? `, ${formula.variant}` : ""}</span>
                    <button className="link" onClick={() => setFormula(null)}>Change</button></div> : (
                    <div className="pop"><div className="inp"><Search size={16} className="muted" /><input style={{ border: "none", outline: "none", flex: 1, font: "inherit" }} value={q} placeholder="070 or White Pearl" onChange={(e) => setQ(e.target.value)} aria-label="Colour code" /></div>
                      {q.trim() && hits.data ? <div className="menu" style={{ left: 0, right: "auto", minWidth: 300 }}>
                        {hits.data.length === 0 ? <div className="muted" style={{ padding: 10 }}>No formula for this colour on {machine?.name}.</div> : hits.data.map((h) => (
                          <button key={h.id} className="menu-item" onClick={() => setFormula(h)}><b>{h.colourCode} {h.name}</b><span>{h.variant || "Standard"}, {h.bases} base paints</span></button>
                        ))}</div> : null}</div>
                  )}
                </Field>
                <Field label="Grams"><input className="inp" inputMode="decimal" value={grams} onChange={(e) => setGrams(e.target.value.replace(/[^0-9.]/g, ""))} placeholder="450" /></Field>
              </div>
              {formula ? <div className="row muted"><span className="swatch" style={{ background: p?.lines[0]?.swatch || "#EEE" }} />Formula found: {formula.bases} base paints. Variant: {formula.variant || "standard"}.
                {formula.usedThisMonth ? ` Used on ${formula.usedThisMonth} ${formula.usedThisMonth === 1 ? "job" : "jobs"} this month.` : ""}</div> : null}
            </div>
            {p ? (
              <div className="panel">
                <div className="hd"><h3>Formula for {fmt(p.grams)} g</h3><div className="r">Prices as of {fmtDate(p.pricesFrom)}, LKR per kg</div></div>
                <div className="tw"><table className="t">
                  <thead><tr><th>Base paint</th><th className="r">Ratio</th><th className="r">Amount</th><th className="r">Price per kg</th><th className="r">Cost</th></tr></thead>
                  <tbody>
                    {p.lines.map((l) => <tr key={l.baseId}><td><span className="row"><span className="swatch" style={{ background: l.swatch || "#FFF" }} /><b>{l.code}</b> {l.name}</span></td>
                      <td className="r">{l.percent}%</td><td className="r"><b>{fmt(l.grams)} g</b></td><td className="r muted">{fmt(l.pricePerKg)}</td><td className="r">{fmt2(l.cost)}</td></tr>)}
                    <tr><td className="muted" colSpan={4}>Machine use, {p.chargePerGram.toFixed(2)} per gram</td><td className="r">{fmt2(p.machineCharge)}</td></tr>
                    <tr className="hl"><td colSpan={2}><b>Paint cost for this job</b></td><td className="r"><b>{fmt(p.grams)} g</b></td><td /><td className="r"><b style={{ fontSize: 18 }}>{fmt2(p.total)}</b></td></tr>
                  </tbody>
                </table></div>
                <div className="row" style={{ padding: 16, gap: 14 }}>
                  <div className="note b" style={{ flex: 1 }}><Info size={17} />Hardener, thinner and clear coat are issued by the store keeper and added to the costing sheet.</div>
                  {can(me, "StoresEdit") ? <button className="btn pri" disabled={(!embedded && !job) || record.isPending} onClick={() => record.mutate()}><Check size={17} />Record mix</button> : null}
                </div>
              </div>
            ) : preview.error ? <div className="note r">{(preview.error as ApiError).message}</div> : null}
          </div>
          {embedded ? null : <BaseLevels machine={machine} bases={bases.data ?? []} />}
        </div>
      )}
      {modal === "import" && machine ? <ImportFormulas machine={machine} onClose={() => setModal("")} /> : null}
      {modal === "prices" ? <Prices bases={bases.data ?? []} onClose={() => setModal("")} /> : null}
      {modal === "setup" ? <Setup machines={machines.data ?? []} onClose={() => setModal("")} /> : null}
    </>
  );
}

function BaseLevels({ machine, bases }: { machine?: MachineRow; bases: BaseRow[] }) {
  const soon = bases.slice(0, 7);
  const rest = bases.length - soon.length;
  return (
    <div className="panel" style={{ padding: "18px 20px" }}>
      <div className="row" style={{ justifyContent: "space-between" }}><b style={{ fontSize: 16 }}>Base paint levels</b><span className="muted">{machine?.name}</span></div>
      <div className="muted" style={{ marginBottom: 8 }}>Refill dates from the last 30 days of use</div>
      {bases.length === 0 ? <div className="muted">No base paints on this machine yet.</div> : soon.map((b) => {
        const kind = b.daysLeft != null && b.daysLeft <= 5 ? "r" : b.daysLeft != null && b.daysLeft <= 7 ? "a" : b.stockKg <= b.refillLevelKg && b.refillLevelKg > 0 ? "a" : "g";
        const pct = b.daysLeft != null ? Math.min(100, (100 * b.daysLeft) / 30) : b.stockKg > 0 ? 100 : 0;
        return (
          <div key={b.id} style={{ padding: "10px 0", borderBottom: "1px solid var(--line2)" }}>
            <div className="row" style={{ justifyContent: "space-between" }}><span><b>{b.code}</b> {b.name}</span>
              <span className={kind === "r" ? "neg" : kind === "a" ? "warn" : ""}>{b.daysLeft == null ? (b.stockKg > 0 ? "Not used lately" : "Empty") : kind !== "g" ? `Refill in ${b.daysLeft} days` : `${b.daysLeft} days`}</span></div>
            <div className="row" style={{ marginTop: 6 }}><div className={`bar lvl-${kind}`} style={{ flex: 1 }}><i style={{ width: `${pct}%` }} /></div><span className="muted sm">{b.stockKg.toFixed(2)} kg</span></div>
          </div>
        );
      })}
      {rest > 0 ? <div className="row" style={{ justifyContent: "space-between", paddingTop: 10 }}><span className="muted">{rest} more base paints</span>
        <b>{bases.slice(7).every((b) => b.daysLeft == null || b.daysLeft >= 14) ? "All above 2 weeks" : ""}</b></div> : null}
    </div>
  );
}

function ImportFormulas({ machine, onClose }: { machine: MachineRow; onClose: () => void }) {
  const qc = useQueryClient();
  const file = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<{ formulas: number; lines: number; errors: string[] } | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const send = async (f: File) => {
    setBusy(true); setErr(null); setResult(null);
    const form = new FormData(); form.append("file", f);
    const res = await fetch(`/api/paint/machines/${machine.id}/import`, { method: "POST", body: form, headers: { "X-Velkora-Request": "1" }, credentials: "same-origin" });
    const body = await res.json().catch(() => null);
    setBusy(false);
    if (!res.ok) { setErr(body?.error?.message ?? "Import failed."); return; }
    setResult(body);
    if (body.formulas) { qc.invalidateQueries({ queryKey: ["paint-machines"] }); qc.invalidateQueries({ queryKey: ["formulas"] }); }
  };
  return (
    <Modal title={`Import formulas for ${machine.name}`} onClose={onClose} width={560}>
      <div style={{ display: "grid", gap: 12 }}>
        <p>One row per base paint in a colour: colour code, colour name, variant, base code and grams of that base in 1000 g. A colour already on this machine is replaced. If any row is wrong, nothing is saved.</p>
        <a className="btn" style={{ justifySelf: "start" }} href={`/api/paint/machines/${machine.id}/template`}>Download the template</a>
        <input ref={file} type="file" accept=".xlsx" hidden onChange={(e) => { const f = e.target.files?.[0]; if (f) send(f); e.target.value = ""; }} />
        <button className="btn pri" style={{ justifySelf: "start" }} disabled={busy} onClick={() => file.current?.click()}><Upload size={16} />{busy ? "Reading the file..." : "Choose the Excel file"}</button>
        {err ? <div className="note r">{err}</div> : null}
        {result && result.errors.length === 0 ? <div className="note g">Imported {result.formulas} colours ({result.lines} lines).</div> : null}
        {result && result.errors.length ? <div className="note r"><div><b>Nothing was saved. Fix these rows and try again:</b><ul style={{ margin: "6px 0 0 18px" }}>{result.errors.map((e) => <li key={e}>{e}</li>)}</ul></div></div> : null}
      </div>
    </Modal>
  );
}

function Prices({ bases, onClose }: { bases: BaseRow[]; onClose: () => void }) {
  const qc = useQueryClient();
  const [prices, setPrices] = useState<Record<number, string>>(Object.fromEntries(bases.map((b) => [b.id, String(b.pricePerKg)])));
  const m = useMutation({
    mutationFn: () => api.put("/api/paint/prices", { prices: bases.map((b) => ({ baseId: b.id, pricePerKg: Number(prices[b.id] || 0) })) }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["paint-bases"] }); qc.invalidateQueries({ queryKey: ["mix-preview"] }); toast("g", "Base prices updated. Mixes already recorded keep their old price."); onClose(); },
    onError: (e) => toast("r", (e as Error).message),
  });
  return (
    <Modal title="Base paint prices, LKR per kg" onClose={onClose} width={520}>
      <div style={{ display: "grid", gap: 4 }}>
        {[...bases].sort((a, b) => a.code.localeCompare(b.code)).map((b) => (
          <div key={b.id} className="row" style={{ justifyContent: "space-between", padding: "6px 0", borderBottom: "1px solid var(--line2)" }}>
            <span><b>{b.code}</b> {b.name} <span className="muted sm">since {fmtDate(b.priceFrom)}</span></span>
            <input className="cell-in num" style={{ width: 110 }} inputMode="decimal" aria-label={`${b.code} price`} value={prices[b.id] ?? ""} onChange={(e) => setPrices({ ...prices, [b.id]: e.target.value.replace(/[^0-9.]/g, "") })} />
          </div>
        ))}
        <div className="row" style={{ marginTop: 12 }}><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button><button className="btn pri" disabled={m.isPending} onClick={() => m.mutate()}>Save prices</button></div>
      </div>
    </Modal>
  );
}

function Setup({ machines, onClose }: { machines: MachineRow[]; onClose: () => void }) {
  const qc = useQueryClient();
  const [mName, setMName] = useState("");
  const [charge, setCharge] = useState("0.40");
  const [b, setB] = useState({ machineId: machines[0]?.id ? String(machines[0].id) : "", code: "", name: "", pricePerKg: "", swatch: "#FFFFFF", refillLevelKg: "1" });
  const fail = (e: unknown) => toast("r", (e as Error).message);
  const addMachine = useMutation({ mutationFn: () => api.post("/api/paint/machines", { name: mName, chargePerGram: Number(charge || 0), isActive: true }),
    onSuccess: () => { setMName(""); qc.invalidateQueries({ queryKey: ["paint-machines"] }); toast("g", "Machine added."); }, onError: fail });
  const addBase = useMutation({ mutationFn: () => api.post("/api/paint/bases", { ...b, machineId: Number(b.machineId), pricePerKg: Number(b.pricePerKg || 0), refillLevelKg: Number(b.refillLevelKg || 0) }),
    onSuccess: () => { setB({ ...b, code: "", name: "", pricePerKg: "" }); qc.invalidateQueries({ queryKey: ["paint-bases"] }); qc.invalidateQueries({ queryKey: ["paint-machines"] }); qc.invalidateQueries({ queryKey: ["stores"] }); toast("g", "Base paint added. Receive its stock through Goods received."); }, onError: fail });
  return (
    <Modal title="Machines and base paints" onClose={onClose} width={640}>
      <div style={{ display: "grid", gap: 16 }}>
        <div>{machines.map((m) => <div key={m.id} className="row" style={{ justifyContent: "space-between", padding: "6px 0", borderBottom: "1px solid var(--line2)" }}><b>{m.name}</b><span className="muted">{m.chargePerGram.toFixed(2)} per gram, {m.bases} bases, {m.formulas} colours</span></div>)}</div>
        <div className="row" style={{ alignItems: "flex-end" }}>
          <Field label="New machine"><input className="inp" value={mName} onChange={(e) => setMName(e.target.value)} placeholder="Machine 2" /></Field>
          <Field label="Charge per gram"><input className="inp" style={{ width: 110 }} inputMode="decimal" value={charge} onChange={(e) => setCharge(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
          <button className="btn" disabled={!mName.trim() || addMachine.isPending} onClick={() => addMachine.mutate()}>Add machine</button>
        </div>
        {machines.length ? <>
          <b>Add a base paint</b>
          <div className="grid" style={{ gridTemplateColumns: "1.2fr 0.7fr 1.4fr 0.9fr 0.6fr 0.8fr", gap: 10, alignItems: "end" }}>
            <Field label="Machine"><select className="inp" value={b.machineId} onChange={(e) => setB({ ...b, machineId: e.target.value })}>{machines.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}</select></Field>
            <Field label="Code"><input className="inp" value={b.code} onChange={(e) => setB({ ...b, code: e.target.value })} placeholder="B01" /></Field>
            <Field label="Name"><input className="inp" value={b.name} onChange={(e) => setB({ ...b, name: e.target.value })} placeholder="White" /></Field>
            <Field label="Price per kg"><input className="inp" inputMode="decimal" value={b.pricePerKg} onChange={(e) => setB({ ...b, pricePerKg: e.target.value.replace(/[^0-9.]/g, "") })} /></Field>
            <Field label="Colour"><input className="inp" type="color" value={b.swatch} onChange={(e) => setB({ ...b, swatch: e.target.value.toUpperCase() })} style={{ padding: 4 }} /></Field>
            <Field label="Refill at kg"><input className="inp" inputMode="decimal" value={b.refillLevelKg} onChange={(e) => setB({ ...b, refillLevelKg: e.target.value.replace(/[^0-9.]/g, "") })} /></Field>
          </div>
          <button className="btn pri" style={{ justifySelf: "start" }} disabled={!b.code.trim() || !b.name.trim() || addBase.isPending} onClick={() => addBase.mutate()}>Add base paint</button>
        </> : null}
      </div>
    </Modal>
  );
}
