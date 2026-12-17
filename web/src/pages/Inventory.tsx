import { useEffect, useState, type ReactNode } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate, useParams } from "react-router-dom";
import { Printer } from "lucide-react";
import { api, ApiError } from "../api";
import type { Inventory, InventoryLine, InventoryState, Job } from "../types";
import { Crumbs, Field, Plate, can, fmtDateTime, toast, useMe } from "../ui";

export const FUEL = ["E", "1/4", "1/2", "3/4", "F"];
const STATES: [InventoryState, string][] = [["Present", "Present"], ["Missing", "Missing"], ["NotApplicable", "N/A"]];

export function InventoryPage({ wizard }: { wizard?: ReactNode }) {
  const { id } = useParams();
  const nav = useNavigate();
  const me = useMe();
  const qc = useQueryClient();
  const editable = can(me, "JobsEdit");
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const inv = useQuery({ queryKey: ["inventory", id], queryFn: () => api.get<Inventory | null>(`/api/jobs/${id}/inventory`) });
  const items = useQuery({ queryKey: ["inventory-items"], queryFn: () => api.get<{ id: number; name: string; isActive: boolean }[]>("/api/settings/inventory-items") });
  const [lines, setLines] = useState<InventoryLine[]>([]);
  const [fuel, setFuel] = useState("");
  const [mileage, setMileage] = useState("");
  const [remarks, setRemarks] = useState("");

  useEffect(() => {
    if (inv.isLoading || !items.data) return;
    const saved = inv.data;
    if (saved) {
      setLines(saved.lines); setFuel(saved.fuelLevel); setMileage(saved.mileage?.toString() ?? ""); setRemarks(saved.remarks);
    } else {
      setLines(items.data.filter((i) => i.isActive).map((i) => ({ itemName: i.name, state: "Present", quantity: null, note: "" })));
      setMileage(job.data?.mileageIn?.toString() ?? "");
    }
  }, [inv.data, inv.isLoading, items.data, job.data]);

  const save = useMutation({
    mutationFn: () => api.put(`/api/jobs/${id}/inventory`, { version: inv.data?.version ?? null, fuelLevel: fuel, mileage: mileage ? Number(mileage) : null, remarks, lines }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["inventory", id] });
      qc.invalidateQueries({ queryKey: ["activity"] });
      if (wizard) { toast("g", "Job opened and check-in saved."); nav(`/jobs/${id}`); }
      else toast("g", "Check-in saved. Print it for the customer to sign, then attach the signed copy.");
    },
    onError: (e) => toast("r", (e as ApiError).message),
  });

  const j = job.data;
  if (!j || inv.isLoading) return <div className="loading">Loading...</div>;
  const set = (i: number, patch: Partial<InventoryLine>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...patch } : l)));

  return (
    <>
      {wizard ? <>
        <div className="ph"><div><Crumbs items={[["Job cards", "/jobs"], ["New job"]]} /><h1>Open a new job</h1>
          <p>Job {j.jobNo} is open. Go through the inspection list with the customer, then save.</p></div>
          <div className="acts"><button className="btn" onClick={() => nav(`/jobs/${j.id}`)}>Skip for now</button>
            {editable ? <button className="btn pri" disabled={save.isPending} onClick={() => save.mutate()}>Save and finish</button> : null}</div></div>
        {wizard}
      </> : <div className="ph"><div><Crumbs items={[["Job cards", "/jobs"], [j.jobNo, `/jobs/${j.id}`], ["Vehicle check-in"]]} />
        <div className="row" style={{ gap: 12 }}><h1>Vehicle check-in</h1><Plate province={j.vehicle.province} no={j.vehicle.plateNo} /><span className="muted">{j.vehicle.make} {j.vehicle.model}</span></div>
        <p>{inv.data ? `Last saved ${fmtDateTime(inv.data.checkedAt)}.` : "What is in and on the vehicle as it comes in."}</p></div>
        <div className="acts">
          <button className="btn" disabled={!inv.data} onClick={() => nav(`/print/inventory/${j.id}`)}><Printer size={16} />Print for signing</button>
          {editable ? <button className="btn pri" disabled={save.isPending} onClick={() => save.mutate()}>Save check-in</button> : null}</div></div>}
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 320px", alignItems: "start" }}>
        <div className="panel">
          <table className="t">
            <thead><tr><th>Item</th><th>State</th><th className="r">Qty</th><th>Note</th></tr></thead>
            <tbody>
              {lines.map((l, i) => (
                <tr key={l.itemName}>
                  <td><b>{l.itemName}</b></td>
                  <td><div className="seg">{STATES.map(([s, label]) => <button key={s} disabled={!editable} className={l.state === s ? "on" : ""} onClick={() => set(i, { state: s })}>{label}</button>)}</div></td>
                  <td className="r"><input className="cell-in num" style={{ width: 60 }} inputMode="numeric" disabled={!editable} value={l.quantity ?? ""}
                    onChange={(e) => set(i, { quantity: e.target.value === "" ? null : Number(e.target.value.replace(/\D/g, "")) })} /></td>
                  <td><input className="cell-in" disabled={!editable} value={l.note} onChange={(e) => set(i, { note: e.target.value })} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="panel" style={{ padding: 18, display: "grid", gap: 12 }}>
          <Field label="Fuel level"><div className="seg" style={{ display: "flex" }}>{FUEL.map((f) => <button key={f} disabled={!editable} style={{ flex: 1 }} className={fuel === f ? "on" : ""} onClick={() => setFuel(f)}>{f}</button>)}</div></Field>
          <Field label="Mileage (km)"><input className="inp" inputMode="numeric" disabled={!editable} value={mileage} onChange={(e) => setMileage(e.target.value.replace(/\D/g, ""))} /></Field>
          <Field label="Remarks (scratches, damage not in the claim, valuables)"><textarea className="inp" rows={5} disabled={!editable} value={remarks} onChange={(e) => setRemarks(e.target.value)} /></Field>
        </div>
      </div>
    </>
  );
}
