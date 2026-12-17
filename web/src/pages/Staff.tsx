import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, useSearchParams } from "react-router-dom";
import { CalendarDays, Download, Fingerprint, HandCoins, Hourglass, UsersRound, Wallet } from "lucide-react";
import { api } from "../api";
import type { WorkerPayView } from "../types";
import { Avatar, Chip, Crumbs, TRADE, can, downloadCsv, fmt, fmtDate, todayIso, useMe } from "../ui";
import { PainterRate, Staff } from "./Settings";

const dash = (n: number) => (n ? fmt(n) : <span className="muted">-</span>);

export function StaffPage() {
  const me = useMe();
  const [params, setParams] = useSearchParams();
  const canPay = can(me, "MoneyView") || can(me, "JobAmountsSet");
  const tab = params.get("tab") ?? (canPay ? "pay" : "people");
  return (
    <>
      {tab === "pay" && canPay ? <WorkerPay tabs={<Tabs tab={tab} set={(t) => setParams({ tab: t })} />} /> : (
        <>
          <div className="ph"><div><Crumbs items={[["Home", "/"], ["Staff and payroll"]]} /><h1>Workshop staff</h1>
            <p>The people who work on the vehicles. They are put on work order sections, and painters are paid per panel.</p></div>
            {canPay ? <div className="acts"><Tabs tab={tab} set={(t) => setParams({ tab: t })} /></div> : null}</div>
          <div className="grid" style={{ gridTemplateColumns: "minmax(0, 760px)", alignItems: "start" }}><Staff /></div>
        </>
      )}
    </>
  );
}

function Tabs({ tab, set }: { tab: string; set: (t: string) => void }) {
  return <div className="seg">{[["people", "Employees"], ["pay", "Worker pay"]].map(([k, l]) => <button key={k} className={tab === k ? "on" : ""} onClick={() => set(k)}>{l}</button>)}</div>;
}

function WorkerPay({ tabs }: { tabs: React.ReactNode }) {
  const me = useMe();
  const [month, setMonth] = useState(todayIso().slice(0, 7));
  const data = useQuery({ queryKey: ["worker-pay", month], queryFn: () => api.get<WorkerPayView>(`/api/worker-pay?month=${month}`) });
  const p = data.data;
  if (data.error) return <div className="note r">{(data.error as Error).message}</div>;
  if (!p) return <div className="loading">Loading...</div>;
  const rows = p.rows;
  const week = (w: { to: string }, i: number) => `Week ${i + 1}, ${fmtDate(w.to).replace(/ \d{4}$/, "")}`;
  return (
    <>
      <div className="ph">
        <div><Crumbs items={[["Home", "/"], ["Staff and payroll"]]} /><h1>Worker pay, {p.period.label}</h1>
          <p>Job pay allowed by the workshop manager and panel pay, less what has been paid out.</p></div>
        <div className="acts">
          {tabs}
          <label className="selectbox"><CalendarDays size={17} /><input type="month" value={month} max={todayIso().slice(0, 7)} onChange={(e) => e.target.value && setMonth(e.target.value)} aria-label="Month" style={{ border: "none", font: "inherit", fontWeight: 600, outline: "none" }} /></label>
          <button className="btn" onClick={() => downloadCsv(`worker-pay-${month}.csv`, ["Employee", "Trade", "Pay type", "Jobs", "Earned", "Paid", "Salary paid", "Repaint deducted", "Repaint still to come off", "Balance"],
            rows.map((r) => [r.name, TRADE[r.trade], r.payBasis === "Monthly" ? "Monthly" : "Per job", r.jobs, r.earned.toFixed(2), r.paid.toFixed(2), r.salary.toFixed(2), r.deducted.toFixed(2), r.toRecover.toFixed(2), r.advances.toFixed(2), r.advanceOpen.toFixed(2), r.balance.toFixed(2)]))}><Download size={17} />Export</button>
        </div>
      </div>
      <div className="grid kpis">
        <div className="panel kpi"><div className="lab"><UsersRound size={17} />Earned this month</div><div className="val">{fmt(p.earned)}</div><div className="sub">{p.workers} {p.workers === 1 ? "worker" : "workers"}, from the costing sheets</div></div>
        <div className="panel kpi"><div className="lab"><HandCoins size={17} />Job pay paid</div><div className="val">{fmt(p.paid)}</div><div className="sub">Recorded in Expenses</div></div>
        <div className="panel kpi"><div className="lab"><Wallet size={17} />Salaries paid</div><div className="val">{fmt(p.salaries)}</div><div className="sub">Office and monthly staff, from Expenses</div></div>
        <div className="panel kpi goodk"><div className="lab"><Hourglass size={17} />Balance to pay</div><div className="val pos">{fmt(p.balance)}</div><div className="sub">Goes to the cash flow when paid</div></div>
      </div>
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 340px", alignItems: "start" }}>
        <div className="panel">
          <div className="tw"><table className="t">
            <thead><tr><th>Employee</th><th>Pay type</th><th className="r">Jobs</th><th className="r">Earned</th><th className="r">Paid</th><th className="r">Repaints</th><th className="r">Advances</th><th className="r">Balance</th></tr></thead>
            <tbody>
              {rows.length === 0 ? <tr><td colSpan={8} className="empty">No workers yet. Add them under Employees.</td></tr> : rows.map((r) => (
                <tr key={r.employeeId}>
                  <td><div className="row"><Avatar name={r.name} size={36} /><div><b>{r.name}</b><div className="muted sm">{TRADE[r.trade]}{r.isActive ? "" : ", left"}</div></div></div></td>
                  <td><Chip kind={r.payBasis === "Monthly" ? "a" : "b"}>{r.payBasis === "Monthly" ? "Monthly" : "Per job"}</Chip></td>
                  <td className="r">{dash(r.jobs)}</td><td className="r">{dash(r.earned)}</td>
                  <td className="r">{r.paid || r.salary ? <>{r.paid ? `-${fmt(r.paid)}` : ""}{r.salary ? <div className="muted sm">Salary {fmt(r.salary)}</div> : null}</> : <span className="muted">-</span>}</td>
                  <td className="r">{r.deducted || r.toRecover ? <>{r.deducted ? `-${fmt(r.deducted)}` : ""}{r.toRecover ? <div className="muted sm">{fmt(r.toRecover)} still to come off</div> : null}</> : <span className="muted">-</span>}</td>
                  <td className="r">{r.advances || r.advanceOpen ? <>{r.advances ? fmt(r.advances) : ""}{r.advanceOpen ? <div className="muted sm">{fmt(r.advanceOpen)} still to come off</div> : null}</> : <span className="muted">-</span>}</td>
                  <td className="r"><b>{r.balance ? fmt(r.balance) : <span className="muted">-</span>}</b></td>
                </tr>
              ))}
              {rows.length ? <tr className="hl"><td colSpan={3}><b>Total</b></td><td className="r"><b>{fmt(p.earned)}</b></td><td className="r"><b>{p.paid ? `-${fmt(p.paid)}` : "-"}</b></td><td className="r"><b>{rows.some((r) => r.deducted) ? `-${fmt(rows.reduce((a, r) => a + r.deducted, 0))}` : "-"}</b></td><td className="r"><b>{fmt(p.balance)}</b></td></tr> : null}
            </tbody>
          </table></div>
          <div style={{ padding: "18px 20px 6px", borderTop: "1px solid var(--line)" }}>
            <b style={{ fontSize: 16 }}>Paid by week</b>
            <div className="muted">Each payment is taken from cash or the bank and shows in Expenses. The balance above is what is still owed, whichever month it was earned.</div>
          </div>
          <div className="weeks">
            {p.weeks.map((w, i) => <div key={w.from}><span>{week(w, i)}</span><b>{fmt(w.amount)}</b></div>)}
            <div><span>Total</span><b>{fmt(p.paid)}</b></div>
          </div>
        </div>
        <div style={{ display: "grid", gap: 16 }}>
          {can(me, "JobAmountsSet") || can(me, "SettingsManage") ? <PainterRate /> : null}
          <div className="panel" style={{ padding: "16px 20px", display: "grid", gap: 10 }}>
            <div className="row" style={{ justifyContent: "space-between" }}><b className="row" style={{ fontSize: 16, gap: 8 }}><Fingerprint size={19} />Attendance and payroll</b><Chip kind="n">Phase 2</Chip></div>
            <div className="muted">Fingerprint attendance, monthly salaries with overtime, weekly advances and the payroll approval come in Phase 2. Until then, salaries and advances are recorded in Expenses.</div>
            {can(me, "ExpensesRecord") ? <Link to="/expenses" className="btn" style={{ justifySelf: "start" }}>Pay a worker</Link> : null}
          </div>
        </div>
      </div>
    </>
  );
}
