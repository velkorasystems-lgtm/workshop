import { useQuery } from "@tanstack/react-query";
import { useNavigate, useSearchParams } from "react-router-dom";
import { api } from "../api";
import type { EstimateRow } from "../types";
import { Crumbs, Plate, fmt, fmtDate } from "../ui";

const STATE: Record<EstimateRow["state"], [string, string]> = {
  draft: ["No lines yet", "n"], entering: ["Entering revision", "a"], assessor: ["With assessor", "r"], customer: ["With customer", "a"],
  pending: ["Lines pending", "a"], approved: ["Approved", "g"],
};
const FILTERS: [string, string][] = [["", "All"], ["assessor", "With assessor"], ["pending", "Lines pending"], ["approved", "Approved"]];

export function EstimatesPage() {
  const nav = useNavigate();
  const [params, setParams] = useSearchParams();
  const state = params.get("state") ?? "";
  const list = useQuery({ queryKey: ["estimates", state], queryFn: () => api.get<EstimateRow[]>(`/api/estimates${state ? `?state=${state}` : ""}`) });
  return (
    <>
      <div className="ph">
        <div><Crumbs items={[["Home", "/"], ["Estimates"]]} /><h1>Estimates</h1><p>Main estimates and supplementaries of open jobs, and closed jobs from the last 90 days.</p></div>
        <div className="acts"><div className="seg">{FILTERS.map(([k, label]) => <button key={k} className={state === k ? "on" : ""} onClick={() => setParams(k ? { state: k } : {})}>{label}</button>)}</div></div>
      </div>
      <div className="panel">
        {list.isLoading ? <div className="loading">Loading...</div> : list.data?.length === 0 ? <div className="empty">No estimates here.</div> : (
          <div className="tw"><table className="t">
            <thead><tr><th>Job no.</th><th>Vehicle</th><th>Estimate</th><th>Insurer</th><th>State</th><th className="r">Estimate</th><th className="r">Approved</th><th>Created</th></tr></thead>
            <tbody>{list.data?.map((e) => (
              <tr key={e.id} className="click" onClick={() => nav(`/estimates/${e.id}`)}>
                <td><b>{e.jobNo}</b></td>
                <td><Plate province={e.province} no={e.plateNo} /><div className="muted" style={{ fontSize: 12.3, marginTop: 3 }}>{e.vehicle}</div></td>
                <td><b>{e.label === "Main" ? "Main" : `Supplementary ${e.label}`}</b><div className="muted sm">{e.estimateNo}</div></td>
                <td>{e.insurer ?? "Personal"}</td>
                <td><span className={`chip c-${STATE[e.state][1]}`}>{STATE[e.state][0]}{e.state === "pending" ? `, ${e.pendingLines}` : ""}</span>{e.revisionNo ? <div className="muted sm">Revision {e.revisionNo}</div> : null}</td>
                <td className="r">{fmt(e.estimateTotal)}</td>
                <td className="r"><b>{e.revisionNo ? fmt(e.approved) : ""}</b></td>
                <td className="muted">{fmtDate(e.createdAt)}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </>
  );
}
