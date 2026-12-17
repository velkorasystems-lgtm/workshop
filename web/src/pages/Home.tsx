import { useQuery } from "@tanstack/react-query";
import { Link, Navigate, useNavigate } from "react-router-dom";
import { api } from "../api";
import { Banknote, ClipboardList, FileClock, ReceiptText, HardDriveDownload, Hourglass, Landmark, Timer, CalendarClock, TriangleAlert, RotateCcw } from "lucide-react";
import type { AttentionItem, HomeView, MoneyKpis, Stage } from "../types";
import { Plate, STAGE, Team, can, daysText, fmt, useMe } from "../ui";
import { QuickBar, useHome } from "../Shell";
import { useState } from "react";
import { DateFilter, rangeOf, type DateRange, type RangeKey } from "../DateFilter";
import { fmtDate } from "../ui";

const BAR: Record<Stage, string> = {
  WithAssessor: "#D2574E", Parts: "#DB9A2B", NoWorkOrder: "#C3C9CF", Denting: "#4A7DC0", Painting: "#4A7DC0",
  Mechanical: "#4A7DC0", WaitingQc: "#A3ABB3", Ready: "#7FB83A",
};
const ORDER: Stage[] = ["WithAssessor", "Parts", "NoWorkOrder", "Denting", "Painting", "Mechanical", "WaitingQc", "Ready"];
const LEGEND: Record<Stage, string> = {
  WithAssessor: "With assessor", Parts: "Parts", NoWorkOrder: "No work order", Denting: "Denting", Painting: "Painting",
  Mechanical: "Mechanical", WaitingQc: "Ready to invoice", Ready: "Ready to invoice",
};

function greeting() {
  const h = Number(new Date().toLocaleString("en-GB", { hour: "numeric", hour12: false, timeZone: "Asia/Colombo" }));
  return h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening";
}

export function HomePage() {
  const me = useMe();
  const nav = useNavigate();
  const home = useHome(me.role !== "Technician");
  const [when, setWhen] = useState<RangeKey>("");
  const [custom, setCustom] = useState<DateRange>({ from: "", to: "" });
  const r = rangeOf(when, custom);
  const qs = r.from || r.to ? `?${r.from ? `from=${r.from}` : ""}${r.from && r.to ? "&" : ""}${r.to ? `to=${r.to}` : ""}` : "";
  const money = useQuery({ queryKey: ["money-kpis", qs], queryFn: () => api.get<MoneyKpis | null>(`/api/money-kpis${qs}`), enabled: can(me, "MoneyView") });
  if (me.role === "Technician") return <Navigate to="/my" replace />;
  if (home.isLoading) return <div className="loading">Loading...</div>;
  if (home.error || !home.data) return <div className="note r">{(home.error as Error)?.message ?? "Could not load the home page."}</div>;
  const h = home.data;
  const m = money.data;
  const today = new Date().toLocaleDateString("en-GB", { weekday: "long", day: "numeric", month: "long", year: "numeric", timeZone: "Asia/Colombo" });
  const shown = ORDER.filter((s) => h.stages[s] > 0 || !["NoWorkOrder", "WaitingQc"].includes(s));
  const faster = h.avgDays != null && h.avgDaysBefore != null ? Math.round((h.avgDaysBefore - h.avgDays) * 10) / 10 : null;

  return (
    <>
      <div className="ph"><div>
        <h1>{greeting()}</h1>
        <p>{today}. {h.inWorkshop} {h.inWorkshop === 1 ? "vehicle is" : "vehicles are"} in the workshop and {h.ready} {h.ready === 1 ? "is" : "are"} ready to go.</p>
      </div></div>
      <QuickBar />
      {can(me, "MoneyView") ? <div className="row" style={{ justifyContent: "space-between", flexWrap: "wrap", gap: 10, marginBottom: 14 }}>
        <DateFilter value={when} custom={custom} onChange={(k, c) => { setWhen(k); setCustom(c); }} allLabel="Today and this month" />
        {m?.from ? <span className="muted">{m.from === m.to ? fmtDate(m.from) : `${fmtDate(m.from)} to ${fmtDate(m.to)}`}: {m.jobsIn} {m.jobsIn === 1 ? "job" : "jobs"} came in, {m.jobsFinished} finished</span> : null}
      </div> : null}

      <div className="grid kpis">
        {m ? <>
          <div className="panel kpi"><div className="lab"><Banknote size={17} />{m.from ? "Collected" : "Collected today"}</div><div className="val">{fmt(m.collectedToday)}</div>
            <div className="sub">{m.collectedToday ? `Cash ${fmt(m.cashToday)}, bank ${fmt(m.bankToday)}, cheque ${fmt(m.chequeToday)}` : m.from ? "Nothing received on these days" : "Nothing received yet today"}</div></div>
          <Link to="/invoices?state=open" className="panel kpi"><div className="lab"><Landmark size={17} />Due from insurers</div><div className="val">{fmt(m.dueFromInsurers)}</div>
            <div className="sub">{m.insurerInvoices} {m.insurerInvoices === 1 ? "invoice" : "invoices"}{m.over60 ? `, ${fmt(m.over60)} over 60 days` : ""}</div></Link>
          <div className="panel kpi"><div className="lab"><ReceiptText size={17} />{m.from ? "Invoiced" : "Invoiced this month"}</div><div className="val">{fmt(m.invoicedThisMonth)}</div>
            <div className="sub">{m.invoicesThisMonth} {m.invoicesThisMonth === 1 ? "invoice" : "invoices"}, {h.openJobs} jobs still open</div></div>
        </> : <>
        <div className="panel kpi"><div className="lab"><ClipboardList size={17} />Open jobs</div><div className="val">{h.openJobs}</div>
          <div className="sub">{h.inWorkshop} in the workshop, {h.ready} ready</div></div>
        <div className="panel kpi"><div className="lab"><FileClock size={17} />With the assessor</div><div className="val">{h.stages.WithAssessor}</div>
          <div className="sub">Estimates waiting for a revision</div></div>
        <div className="panel kpi"><div className="lab"><Hourglass size={17} />Working before approval</div><div className="val">{h.workBeforeApproval}</div>
          <div className="sub">{h.workBeforeApproval ? "Allowed by the assessor, revision not in" : "None at the moment"}</div></div>
        </>}
        <div className="panel kpi"><div className="lab"><Timer size={17} />Average time in workshop</div>
          <div className="val">{h.avgDays != null ? `${h.avgDays} ${h.avgDays === 1 ? "day" : "days"}` : "-"}</div>
          <div className="sub">{h.avgDays == null ? "Shows once jobs are finished" : faster != null && faster > 0 ? <><b className="pos">{faster} days faster</b> than the 30 days before</>
            : faster != null && faster < 0 ? <><b className="neg">{-faster} days slower</b> than the 30 days before</> : `${h.finishedLast30} ${h.finishedLast30 === 1 ? "job" : "jobs"} in the last 30 days`}</div></div>
      </div>

      {h.personal ? <PersonalWork p={h.personal} /> : null}
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 340px", alignItems: "start" }}>
        <div className="panel">
          <div className="hd"><h3>Where the vehicles are</h3><div className="r">{h.openJobs} jobs open</div></div>
          {h.openJobs > 0 ? (
            <div style={{ padding: "16px 20px 6px" }}>
              <div className="stagebar">{ORDER.filter((s) => h.stages[s] > 0).map((s) => <i key={s} style={{ flex: h.stages[s], background: BAR[s] }} title={`${LEGEND[s]}: ${h.stages[s]}`} />)}</div>
              <div className="stagelegend">{shown.map((s) => (
                <div key={s}><i style={{ background: BAR[s] }} /><div><b>{h.stages[s]}</b><span>{LEGEND[s]}</span></div></div>
              ))}</div>
            </div>
          ) : null}
          {h.vehicles.length === 0 ? <div className="empty">No open jobs. New jobs show here when a vehicle comes in.</div> : (
            <div className="tw"><table className="t compact">
              <thead><tr><th>Job no.</th><th>Vehicle</th><th>Insurer</th><th>Section</th><th>Team</th><th>In section</th><th className="r">Value (LKR)</th></tr></thead>
              <tbody>{h.vehicles.map((v) => (
                <tr key={v.jobId} className="click" onClick={() => nav(`/jobs/${v.jobId}`)}>
                  <td><b>{v.jobNo}</b></td>
                  <td><Plate province={v.province} no={v.plateNo} /><div className="muted" style={{ fontSize: 12.3, marginTop: 3 }}>{v.vehicle}</div></td>
                  <td>{v.insurer ?? (v.jobType === "Mechanical" ? "Mechanical" : "Personal")}</td>
                  <td><span className={`chip c-${STAGE[v.stage][1]}`}>{STAGE[v.stage][0]}</span></td>
                  <td><Team people={v.team} /></td>
                  <td className={v.days > 3 ? "neg" : ""}>{daysText(v.days)}</td>
                  <td className="r"><b>{fmt(v.value)}</b>{v.valueApproved ? null : <div className="muted sm">estimate</div>}</td>
                </tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
        <Attention items={h.attention} />
      </div>
    </>
  );
}

/** What customers still owe on their own bills, and this month's jobs and profit by kind of job. */
function PersonalWork({ p }: { p: NonNullable<HomeView["personal"]> }) {
  const nav = useNavigate();
  const profits = p.thisMonth.some((t) => t.profit != null);
  return (
    <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr)", alignItems: "start" }}>
      <div className="panel">
        <div className="hd"><h3>Customers still to pay</h3><div className="r"><button className="link" onClick={() => nav("/outstanding")}>Outstanding</button></div></div>
        {([["Personal mechanical jobs", p.dueMechanical, p.dueMechanicalJobs], ["Personal paint and denting jobs", p.duePaint, p.duePaintJobs], ["Customer's share on insurance jobs", p.dueOnClaims, p.dueOnClaimsJobs]] as [string, number, number][])
          .map(([k, v, n]) => <div key={k} className="lrow"><div><b>{k}</b><div className="muted sm">{n ? `${n} ${n === 1 ? "job" : "jobs"}` : "None"}</div></div><b className={v ? "warn" : "muted"}>{fmt(v)}</b></div>)}
      </div>
      <div className="panel">
        <div className="hd"><h3>This month by kind of job</h3></div>
        <table className="t"><thead><tr><th>Kind</th><th className="r">Jobs in</th>{profits ? <th className="r">Gross profit, invoiced</th> : null}</tr></thead>
          <tbody>{p.thisMonth.map((t) => <tr key={t.type}><td><b>{t.type}</b></td><td className="r">{t.jobs}</td>{profits ? <td className="r">{t.profit != null ? fmt(Math.round(t.profit)) : "-"}</td> : null}</tr>)}</tbody></table>
      </div>
    </div>
  );
}

const KIND: Record<string, [React.ReactNode, string]> = {
  late: [<Timer size={18} key="i" />, "r"], approval: [<Hourglass size={18} key="i" />, "a"], assessor: [<FileClock size={18} key="i" />, "a"],
  repaint: [<RotateCcw size={18} key="i" />, "a"],
  promised: [<CalendarClock size={18} key="i" />, "r"], backup: [<HardDriveDownload size={18} key="i" />, "b"], money: [<Landmark size={18} key="i" />, "b"],
};

function Attention({ items }: { items: AttentionItem[] }) {
  return (
    <div className="panel">
      <div className="hd"><h3>Needs your attention</h3><div className="r">{items.length}</div></div>
      {items.length === 0 ? <div className="empty">Nothing needs you right now.</div> : items.map((a, i) => {
        const [icon, kind] = KIND[a.kind] ?? [<TriangleAlert size={18} key="i" />, "a"];
        return (
          <div key={i} className="att">
            <span className={`atticon c-${kind}`}>{icon}</span>
            <div>
              {a.link && !a.linkText ? <Link to={a.link} className="atttitle">{a.title}</Link> : <b className="atttitle">{a.title}</b>}
              <p>{a.detail}</p>
              {a.link && a.linkText ? <Link to={a.link} className="btn pri sm" style={{ marginTop: 8 }}>{a.linkText === "Open list" && a.link.startsWith("/jobs/") ? "Open job" : a.linkText}</Link> : null}
            </div>
          </div>
        );
      })}
    </div>
  );
}
