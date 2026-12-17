import { useState, type ReactNode } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Link } from "react-router-dom";
import { Download, Landmark, Scale, TrendingUp, Wallet } from "lucide-react";
import { api } from "../api";
import type { FinanceView, StatementLine } from "../types";
import { Chip, Crumbs, JOB_TYPE, Plate, downloadCsv, fmt, fmtDate, todayIso } from "../ui";
import { FinanceJobFinder } from "./FinanceJob";

type Preset = "month" | "last" | "quarter" | "year" | "custom";

function range(p: Preset, from: string, to: string): [string, string] {
  const t = todayIso();
  const y = Number(t.slice(0, 4)), m = Number(t.slice(5, 7));
  const iso = (yy: number, mm: number, dd: number) => `${yy}-${String(mm).padStart(2, "0")}-${String(dd).padStart(2, "0")}`;
  const lastDay = (yy: number, mm: number) => new Date(Date.UTC(yy, mm, 0)).getUTCDate();
  if (p === "month") return [iso(y, m, 1), t];
  if (p === "last") { const yy = m === 1 ? y - 1 : y, mm = m === 1 ? 12 : m - 1; return [iso(yy, mm, 1), iso(yy, mm, lastDay(yy, mm))]; }
  if (p === "quarter") { const q = Math.floor((m - 1) / 3) * 3 + 1; return [iso(y, q, 1), t]; }
  if (p === "year") return [iso(y, 1, 1), t];
  return [from || iso(y, m, 1), to || t];
}

const pct = (n: number) => `${n.toFixed(1)}%`;

/** One line of a statement: name on the left, amount on the right, a total line in bold with a rule above. */
function SLine({ name, amount, note, total, minus, big, indent }: { name: ReactNode; amount: number; note?: string | null; total?: boolean; minus?: boolean; big?: boolean; indent?: boolean }) {
  return (
    <div className={`sline${total ? " total" : ""}${big ? " big" : ""}${indent ? " ind" : ""}`}>
      <span>{name}{note ? <em>{note}</em> : null}</span>
      <b className={amount < 0 ? "neg" : undefined}>{minus && amount !== 0 ? `(${fmt(amount)})` : fmt(amount)}</b>
    </div>
  );
}

const Lines = ({ items, minus }: { items: StatementLine[]; minus?: boolean }) =>
  <>{items.map((l) => <SLine key={`${l.account}-${l.name}`} name={l.name} amount={l.amount} note={l.note} minus={minus} indent />)}</>;

export function FinancePage() {
  const [preset, setPreset] = useState<Preset>("month");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [f, t] = range(preset, from, to);
  const data = useQuery({ queryKey: ["finance", f, t], queryFn: () => api.get<FinanceView>(`/api/finance?from=${f}&to=${t}`), placeholderData: keepPreviousData });
  const d = data.data;
  if (data.error && !d) return <div className="note r">{(data.error as Error).message}</div>;
  if (!d) return <div className="loading">Loading...</div>;
  const i = d.income;
  const totalExpenses = i.totalCostOfJobs + i.totalOverheads;
  const maxMonth = Math.max(1, ...d.months.map((m) => Math.max(Math.abs(m.revenue), Math.abs(m.netProfit))));
  const exportStatement = () => downloadCsv(`income-statement-${d.period.from}-to-${d.period.to}.csv`, ["Section", "Line", "Amount"], [
    ...i.revenue.map((l) => ["Revenue", l.name, l.amount.toFixed(2)]), ["Revenue", "Gross revenue", i.grossRevenue.toFixed(2)],
    ...i.revenueDeductions.map((l) => ["Less", l.name, (-l.amount).toFixed(2)]), ["Revenue", "Net revenue", i.netRevenue.toFixed(2)],
    ...i.costOfJobs.map((l) => ["Cost of jobs", l.name, (-l.amount).toFixed(2)]), ["Result", "Gross profit", i.grossProfit.toFixed(2)],
    ...i.overheads.map((l) => ["Operating expenses", l.name, (-l.amount).toFixed(2)]), ["Result", "Net profit", i.netProfit.toFixed(2)],
  ]);
  const exportJobs = () => downloadCsv(`job-profit-${d.period.from}-to-${d.period.to}.csv`,
    ["Job", "Vehicle", "Type", "Insurer", "Income", "Insurer deductions", "Parts", "Materials", "Technician pay", "Job expenses", "Profit", "Margin %"],
    d.jobs.map((j) => [j.jobNo, `${j.province} ${j.plateNo}`, JOB_TYPE[j.jobType], j.insurer ?? "", j.income.toFixed(2), j.deductions.toFixed(2), j.parts.toFixed(2),
      j.materials.toFixed(2), j.labour.toFixed(2), j.jobExpenses.toFixed(2), j.profit.toFixed(2), j.marginPercent.toFixed(1)]));

  return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Finance"]]} /><div className="row" style={{ gap: 12 }}><h1>Finance, {d.period.label}</h1><Chip kind="k">Owner only</Chip></div>
        <p>Built from the accounts journal. Income counts when it is invoiced and costs when they are incurred, so every figure here ties back to the same entries.</p></div>
        <div className="acts" style={{ flexWrap: "wrap" }}>
          <FinanceJobFinder />
          <a className="btn" href={`/api/finance/job-details.xlsx?from=${f}&to=${t}`} download><Download size={16} />JOB DETAILS Excel</a>
          <div className="seg">{([["month", "This month"], ["last", "Last month"], ["quarter", "This quarter"], ["year", "This year"], ["custom", "Dates"]] as [Preset, string][]).map(([k, l]) =>
            <button key={k} className={preset === k ? "on" : ""} onClick={() => { setPreset(k); if (k === "custom" && !from) { setFrom(f); setTo(t); } }}>{l}</button>)}</div>
          {preset === "custom" ? <span className="row" style={{ gap: 6 }}>
            <input className="inp" type="date" value={from} max={to || undefined} onChange={(e) => setFrom(e.target.value)} aria-label="From" />
            <input className="inp" type="date" value={to} min={from || undefined} onChange={(e) => setTo(e.target.value)} aria-label="To" /></span> : null}
        </div></div>

      <div className="grid kpis">
        <div className="panel kpi"><div className="lab"><TrendingUp size={17} />Total income</div><div className="val">{fmt(i.netRevenue)}</div><div className="sub">After insurer deductions and discounts</div></div>
        <div className="panel kpi"><div className="lab"><Wallet size={17} />Total expenses</div><div className="val">{fmt(totalExpenses)}</div><div className="sub">Jobs {fmt(i.totalCostOfJobs)}, running {fmt(i.totalOverheads)}</div></div>
        <div className="panel kpi"><div className="lab"><Scale size={17} />Gross profit</div><div className={`val ${i.grossProfit < 0 ? "neg" : ""}`}>{fmt(i.grossProfit)}</div><div className="sub">{pct(i.grossMarginPercent)} of income</div></div>
        <div className="panel kpi"><div className="lab"><Landmark size={17} />Net profit</div><div className={`val ${i.netProfit < 0 ? "neg" : ""}`}>{fmt(i.netProfit)}</div><div className="sub">{pct(i.netMarginPercent)} of income</div></div>
      </div>

      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1.15fr) minmax(0,1fr)", alignItems: "start" }}>
        <div className="panel stmt">
          <div className="hd"><h3>Income statement</h3><div className="r"><button className="btn sm" onClick={exportStatement}><Download size={15} />Export</button></div></div>
          <div className="sbody">
            <div className="shd">Revenue</div>
            <Lines items={i.revenue} />
            <SLine name="Gross revenue" amount={i.grossRevenue} total />
            <Lines items={i.revenueDeductions} minus />
            <SLine name="Net revenue" amount={i.netRevenue} total />
            <div className="shd">Cost of jobs</div>
            <Lines items={i.costOfJobs} minus />
            <SLine name="Total cost of jobs" amount={i.totalCostOfJobs} minus total />
            <SLine name={<>Gross profit <span className="muted">{pct(i.grossMarginPercent)}</span></>} amount={i.grossProfit} total big />
            <div className="shd">Operating expenses</div>
            <Lines items={i.overheads} minus />
            <SLine name="Total operating expenses" amount={i.totalOverheads} minus total />
            <SLine name={<>Net profit <span className="muted">{pct(i.netMarginPercent)}</span></>} amount={i.netProfit} total big />
          </div>
        </div>

        <div style={{ display: "grid", gap: 16 }}>
          <div className="panel stmt">
            <div className="hd"><h3>Cash flow</h3><div className="r muted sm">Cash in hand and bank</div></div>
            <div className="sbody">
              <SLine name="Opening balance" amount={d.cash.opening} total />
              <div className="shd">Money in</div>
              {d.cash.in.length ? <Lines items={d.cash.in} /> : <div className="muted sm sempty">Nothing came in.</div>}
              <SLine name="Total in" amount={d.cash.totalIn} total />
              <div className="shd">Money out</div>
              {d.cash.out.length ? <Lines items={d.cash.out} minus /> : <div className="muted sm sempty">Nothing went out.</div>}
              <SLine name="Total out" amount={d.cash.totalOut} minus total />
              <SLine name="Closing balance" amount={d.cash.closing} total big />
            </div>
          </div>

          <div className="panel">
            <div className="hd"><h3>Last six months</h3></div>
            <div className="months">
              {d.months.map((m) => (
                <div key={m.month} className="mcol" title={`${m.month}: income ${fmt(m.revenue)}, net profit ${fmt(m.netProfit)}`}>
                  <div className="mbars">
                    <i className="rev" style={{ height: `${(100 * Math.max(0, m.revenue)) / maxMonth}%` }} />
                    <i className={m.netProfit < 0 ? "loss" : "np"} style={{ height: `${(100 * Math.abs(m.netProfit)) / maxMonth}%` }} />
                  </div>
                  <span>{m.month}</span>
                </div>
              ))}
            </div>
            <div className="row muted sm" style={{ gap: 14, padding: "0 20px 14px" }}>
              <span className="row" style={{ gap: 6 }}><i className="legendsq" style={{ background: "#B9DC8E" }} />Income</span>
              <span className="row" style={{ gap: 6 }}><i className="legendsq" style={{ background: "#3D7A1C" }} />Net profit</span>
              <span className="row" style={{ gap: 6 }}><i className="legendsq" style={{ background: "#D2574E" }} />Net loss</span>
            </div>
          </div>
        </div>
      </div>

      <div className="panel stmt">
        <div className="hd"><h3>Balance sheet at {fmtDate(d.period.to)}</h3>
          <div className="r">{d.balance.balances ? <Chip kind="g">Balances</Chip> : <Chip kind="r">Does not balance, tell support</Chip>}</div></div>
        <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 0 }}>
          <div className="sbody">
            <div className="shd">What the garage has</div>
            <Lines items={d.balance.assets.filter((a) => a.amount !== 0)} />
            <SLine name="Total assets" amount={d.balance.totalAssets} total big />
          </div>
          <div className="sbody" style={{ borderLeft: "1px solid var(--line2)" }}>
            <div className="shd">What the garage owes</div>
            <Lines items={d.balance.liabilities.filter((a) => a.amount !== 0)} />
            <SLine name="Total liabilities" amount={d.balance.totalLiabilities} total />
            <div className="shd">Owner's equity</div>
            <SLine name="Owner's capital" amount={d.balance.ownerCapital} indent />
            <SLine name="Profit kept in the business" amount={d.balance.retainedProfit} indent />
            <SLine name="Liabilities and equity" amount={d.balance.totalLiabilities + d.balance.totalEquity} total big />
          </div>
        </div>
      </div>

      <div className="panel">
        <div className="hd"><h3>Profit by job</h3><div className="r"><span className="muted sm">Jobs billed in the period, with every cost booked to them</span>
          <button className="btn sm" disabled={!d.jobs.length} onClick={exportJobs}><Download size={15} />Export</button></div></div>
        {d.jobs.length === 0 ? <div className="empty">No job was billed in this period.</div> : (
          <div className="tw"><table className="t tight">
            <thead><tr><th>Job no.</th><th>Vehicle</th><th className="r">Income</th><th className="r">Deductions</th><th className="r">Parts</th><th className="r">Materials</th><th className="r">Technician pay</th><th className="r">Job expenses</th><th className="r">Profit</th><th className="r">Margin</th></tr></thead>
            <tbody>
              {d.jobs.map((j) => (
                <tr key={j.jobId}>
                  <td><Link to={`/finance/jobs/${j.jobId}`} style={{ textDecoration: "none", color: "inherit" }}><b>{j.jobNo}</b>
                    <div className="muted sm">{j.insurer ?? "Personal"}</div></Link></td>
                  <td><Link to={`/finance/jobs/${j.jobId}`} style={{ textDecoration: "none", color: "inherit" }}><Plate province={j.province} no={j.plateNo} />
                    <div className="muted" style={{ fontSize: 12.3, marginTop: 3 }}>{j.vehicle}</div></Link></td>
                  <td className="r">{fmt(j.income)}</td><td className="r muted">{j.deductions ? fmt(j.deductions) : ""}</td>
                  <td className="r">{fmt(j.parts)}</td><td className="r">{fmt(j.materials)}</td><td className="r">{fmt(j.labour)}</td><td className="r">{j.jobExpenses ? fmt(j.jobExpenses) : ""}</td>
                  <td className={`r ${j.profit < 0 ? "neg" : ""}`}><b>{fmt(j.profit)}</b></td><td className={`r ${j.profit < 0 ? "neg" : ""}`}>{pct(j.marginPercent)}</td>
                </tr>
              ))}
            </tbody>
          </table></div>
        )}
      </div>
      <div className="grid kpis" style={{ gridTemplateColumns: "repeat(3, minmax(0,1fr))" }}>
        <Link to="/outstanding" className="panel kpi"><div className="lab">Still to collect</div><div className="val">{fmt(d.receivable)}</div><div className="sub">From insurers and customers</div></Link>
        <Link to="/purchasing" className="panel kpi"><div className="lab">Owed to shops</div><div className="val">{fmt(d.payable)}</div><div className="sub">Unpaid credit bills</div></Link>
        <Link to="/stores" className="panel kpi"><div className="lab">Stock on the shelves</div><div className="val">{fmt(d.stockValue)}</div><div className="sub">At its rate</div></Link>
      </div>
    </>
  );
}
