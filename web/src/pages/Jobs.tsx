import { useEffect, useState } from "react";
import { Search } from "lucide-react";
import { useQuery, keepPreviousData } from "@tanstack/react-query";
import { useNavigate, useSearchParams } from "react-router-dom";
import { api } from "../api";
import type { JobListItem, JobStatus, Page } from "../types";
import { Chip, Plate, STATUS, fmtDate } from "../ui";
import { Crumbs } from "../ui";
import { DateFilter, rangeOf, type RangeKey } from "../DateFilter";

const FILTERS: (JobStatus | "")[] = ["", "Open", "InWorkshop", "Completed", "Closed", "Cancelled"];

export function JobsPage() {
  const nav = useNavigate();
  const [params, setParams] = useSearchParams();
  const q = params.get("q") ?? "";
  const status = (params.get("status") ?? "") as JobStatus | "";
  const flag = params.get("flag") ?? "";
  const [page, setPage] = useState(1);
  const when = (params.get("when") ?? "") as RangeKey;
  const custom = { from: params.get("from") ?? "", to: params.get("to") ?? "" };
  const r = rangeOf(when, custom);
  const dates = `${r.from ? `&from=${r.from}` : ""}${r.to ? `&to=${r.to}` : ""}`;
  const jobs = useQuery({
    queryKey: ["jobs", q, status, flag, page, dates],
    queryFn: () => api.get<Page<JobListItem>>(`/api/jobs?q=${encodeURIComponent(q)}${status ? `&status=${status}` : ""}${flag ? `&flag=${flag}` : ""}${dates}&page=${page}&size=25`),
    placeholderData: keepPreviousData,
  });
  const set = (k: string, v: string) => {
    const p = new URLSearchParams(params);
    if (v) p.set(k, v); else p.delete(k);
    setParams(p);
    setPage(1);
  };
  const setWhen = (k: RangeKey, c: { from: string; to: string }) => {
    const p = new URLSearchParams(params);
    if (k) p.set("when", k); else p.delete("when");
    if (k === "range") { if (c.from) p.set("from", c.from); else p.delete("from"); if (c.to) p.set("to", c.to); else p.delete("to"); } else { p.delete("from"); p.delete("to"); }
    setParams(p);
    setPage(1);
  };
  // The search box: they work by job number, so it is the first thing on the page. Also finds plates, customers and claim numbers.
  const [box, setBox] = useState(q);
  useEffect(() => setBox(q), [q]);
  useEffect(() => { const t = setTimeout(() => { if (box.trim() !== q) set("q", box.trim()); }, 350); return () => clearTimeout(t); }, [box]); // eslint-disable-line react-hooks/exhaustive-deps
  const pages = jobs.data ? Math.max(1, Math.ceil(jobs.data.total / jobs.data.pageSize)) : 1;

  return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Job cards"]]} /><h1>Job cards</h1><p>{flag === "wba" ? "Jobs working before assessor approval." : q ? `Results for "${q}"` : "All jobs, newest first."}</p></div>
        <div className="acts"><div className="seg">
          {FILTERS.map((f) => <button key={f} className={status === f ? "on" : ""} onClick={() => set("status", f)}>{f ? STATUS[f][0] : "All"}</button>)}
        </div></div></div>
      <div className="row" style={{ justifyContent: "space-between", flexWrap: "wrap", gap: 10, marginBottom: 14 }}>
        <div className="row" style={{ gap: 10, flexWrap: "wrap" }}>
          <div className="jobsearch"><Search size={16} /><input value={box} autoFocus placeholder="Job number, vehicle number, customer or claim no." aria-label="Search job cards"
            onChange={(e) => setBox(e.target.value)} onKeyDown={(e) => { if (e.key === "Enter") set("q", box.trim()); }} /></div>
          <DateFilter value={when} custom={custom} onChange={setWhen} />
        </div>
        {jobs.data ? <span className="muted">{jobs.data.total} {jobs.data.total === 1 ? "job" : "jobs"}{when ? " came in on these days" : ""}</span> : null}
      </div>
      <div className="panel">
        {jobs.isLoading ? <div className="loading">Loading...</div> : jobs.error ? <div className="note r">{(jobs.error as Error).message}</div> :
          jobs.data!.items.length === 0 ? <div className="empty">No job cards found.</div> : (
            <table className="t">
              <thead><tr><th>Job no.</th><th>Vehicle</th><th>Customer</th><th>Insurer</th><th>Accident</th><th>Vehicle in</th><th>Status</th></tr></thead>
              <tbody>
                {jobs.data!.items.map((j) => (
                  <tr key={j.id} className="click" onClick={() => nav(`/jobs/${j.id}`)}>
                    <td><b>{j.jobNo}</b>{j.repaints ? <div><Chip kind="a">{j.repaints === 1 ? "Repaint" : `${j.repaints} repaints`}</Chip></div> : null}</td>
                    <td><Plate province={j.province} no={j.plateNo} /><div className="muted" style={{ fontSize: 12.3, marginTop: 3 }}>{j.vehicle}</div></td>
                    <td>{j.customer}</td>
                    <td>{j.insurer ?? <span className="muted">Personal</span>}</td>
                    <td className="muted">{fmtDate(j.accidentDate)}</td>
                    <td className="muted">{fmtDate(j.vehicleInAt)}</td>
                    <td><span className="row" style={{ gap: 6 }}><Chip kind={STATUS[j.status][1]}>{STATUS[j.status][0]}</Chip>
                      {j.workAllowedBeforeApproval ? <Chip kind="a">Before approval</Chip> : null}</span></td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </div>
      {jobs.data && pages > 1 ? (
        <div className="row" style={{ justifyContent: "flex-end" }}>
          <span className="muted">Page {page} of {pages}, {jobs.data.total} jobs</span>
          <button className="btn sm" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</button>
          <button className="btn sm" disabled={page >= pages} onClick={() => setPage(page + 1)}>Next</button>
        </div>
      ) : null}
    </>
  );
}
