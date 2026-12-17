import { useQuery } from "@tanstack/react-query";
import { Link } from "react-router-dom";
import { api } from "../api";
import type { LiveView } from "../types";
import { Avatar, Crumbs, Plate, ROLE, TRADE, fmtDateTime } from "../ui";
import type { Role, Trade } from "../types";

function ago(iso: string) {
  const min = Math.round((Date.now() - new Date(iso).getTime()) / 60000);
  if (min < 1) return "Just now";
  if (min < 60) return `${min} min ago`;
  if (min < 24 * 60) return `${Math.round(min / 60)} h ago`;
  return fmtDateTime(iso);
}

export function LivePage() {
  const live = useQuery({ queryKey: ["live"], queryFn: () => api.get<LiveView>("/api/live"), refetchInterval: 20_000 });
  if (live.isLoading) return <div className="loading">Loading...</div>;
  if (!live.data) return <div className="note r">{(live.error as Error)?.message ?? "Could not load the live board."}</div>;
  const l = live.data;
  const max = Math.max(1, ...l.week.map((w) => w.sections));
  return (
    <>
      <div className="ph">
        <div><Crumbs items={[["Home", "/"], ["Live board"]]} /><h1>Live board</h1><p>Who is working on what, right now. Updates by itself.</p></div>
        <div className="acts legendrow"><span><i className="d-working" />Working</span><span><i className="d-waiting" />Waiting</span><span><i className="d-late" />Running late</span></div>
      </div>
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 400px", alignItems: "start" }}>
        <div style={{ display: "grid", gap: 16 }}>
          <div className="grid" style={{ gridTemplateColumns: "repeat(auto-fill, minmax(230px, 1fr))", gap: 14 }}>
            {l.people.map((p) => (
              <div key={`${p.kind}-${p.id}`} className="panel lcard">
                <div className="row" style={{ alignItems: "flex-start" }}>
                  <Avatar name={p.name} size={44} />
                  <div style={{ flex: 1, minWidth: 0 }}><b>{p.name}</b><span>{p.kind === "user" ? ROLE[p.role as Role] : TRADE[p.role as Trade]}</span></div>
                  <i className={`d-${p.dot}`} title={p.dot} />
                </div>
                <div className="doing">{p.doing}{p.plateNo ? <> <Plate province={p.province ?? undefined} no={p.plateNo} /></> : null}</div>
                <div className="row muted" style={{ justifyContent: "space-between" }}><span>{p.kind === "user" ? "Done today" : "Sections done today"}</span><b className="ink">{p.doneToday}</b></div>
              </div>
            ))}
          </div>
          <div className="panel" style={{ padding: "16px 20px" }}>
            <div className="row" style={{ justifyContent: "space-between", marginBottom: 12 }}><b style={{ fontSize: 15 }}>Sections finished this week, by technician</b><span className="muted">Mon to today</span></div>
            {l.week.length === 0 ? <div className="muted">No sections finished yet this week.</div> : (
              <div className="grid" style={{ gridTemplateColumns: "repeat(auto-fill, minmax(170px, 1fr))", gap: 18 }}>
                {l.week.map((w) => (
                  <div key={w.employeeId}>
                    <div className="row" style={{ gap: 8 }}><Avatar name={w.name} size={26} /><b>{w.name.split(" ")[0]}</b><span className="muted">{TRADE[w.trade]}</span></div>
                    <div className="row muted" style={{ justifyContent: "space-between", margin: "8px 0 5px" }}><span>Sections</span><b className="ink">{w.sections}</b></div>
                    <div className="bar"><i style={{ width: `${(100 * w.sections) / max}%` }} /></div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>
        <div className="panel">
          <div className="hd"><h3>Just now</h3></div>
          <div className="feed">
            {l.justNow.length === 0 ? <div className="empty">Nothing yet today.</div> : l.justNow.map((a) => (
              <div key={a.id} className="feeditem">
                <Avatar name={a.userName ?? "System"} size={32} />
                <div><div><b>{a.userName ?? "System"}</b> {a.text}{a.plateNo && a.jobId ? <> for <Link to={`/jobs/${a.jobId}`}><Plate province={a.province ?? undefined} no={a.plateNo} /></Link></> : null}</div><span>{ago(a.at)}</span></div>
              </div>
            ))}
          </div>
        </div>
      </div>
    </>
  );
}
