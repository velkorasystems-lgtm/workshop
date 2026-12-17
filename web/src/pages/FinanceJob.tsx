import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate, useParams } from "react-router-dom";
import { Search } from "lucide-react";
import { api } from "../api";
import type { BillProfit, Job, JobFinance, JobListItem, Page } from "../types";
import { BillTag, Chip, Crumbs, Plate, STATUS, fmt, fmtDate, fmtPanels } from "../ui";
import { JobBar } from "../JobBar";

const CHARGE = { ChargeCustomer: "Charged to customer", FreeService: "Free service", CostOnly: "Job cost only" } as const;

/** Approved against actual for one job, next to where the job is in the workshop. Owner only. */
export function FinanceJobPage() {
  const { id } = useParams();
  const f = useQuery({ queryKey: ["finance-job", id], queryFn: () => api.get<JobFinance>(`/api/finance/jobs/${id}`) });
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  if (f.isLoading) return <div className="loading">Loading...</div>;
  if (f.error || !f.data) return <div className="note r">{(f.error as Error)?.message ?? "Job not found."}</div>;
  const x = f.data;
  const j = job.data;
  const row = (name: string, approved: number | null, actual: number | null, note?: string) => (
    <tr key={name}><td>{name}{note ? <div className="muted sm">{note}</div> : null}</td>
      <td className="r">{approved == null ? "" : fmt(approved)}</td><td className="r">{actual == null ? "" : fmt(actual)}</td>
      <td className={`r ${approved != null && actual != null && approved - actual < 0 ? "neg" : ""}`}>{approved != null && actual != null ? fmt(approved - actual) : ""}</td></tr>
  );
  return (
    <>
      <JobBar jobId={id} />
      <div className="ph"><div><Crumbs items={[["Finance", "/finance"], [x.jobNo]]} />
        <div className="row" style={{ gap: 14 }}><Plate province={x.province} no={x.plateNo} size="lg" /><div><h1>{x.make} {x.model}, {x.jobNo}</h1>
          <p className="meta">{x.customer}<i>|</i>{x.categories.join(" + ") || "Repaint"}{x.insurers ? <><i>|</i>{x.insurers}</> : null}<i>|</i>In {fmtDate(x.inAt)}{x.outAt ? `, out ${fmtDate(x.outAt)}` : ""}</p></div></div></div>
        <div className="acts"><Chip kind={STATUS[x.status][1]}>{STATUS[x.status][0]}</Chip><Link className="btn" to={`/jobs/${x.jobId}`}>Open the job card</Link></div></div>

      {j ? <div className="panel route compact">
        {j.steps.map((s) => <div key={s.name} className={`st ${s.state === "done" ? "done" : s.state === "current" ? "cur" : ""}`}><div className="dotx" /><b>{s.name}</b>{s.label ?? ""}</div>)}
      </div> : null}
      {x.workBeforeApproval ? <div className="note a">Work started before the assessor's approval. {x.pendingLines} line{x.pendingLines === 1 ? " is" : "s are"} still with him, so approved amounts can still change.</div> : null}
      {x.revenueIsEstimate ? <div className="note b">Not billed yet. Income below is what has been approved so far; profit becomes final when the invoices are made.</div> : null}

      <div className="grid kpis">
        <div className="panel kpi"><div className="lab">Estimated</div><div className="val">{fmt(x.estimated)}</div><div className="sub">As first priced</div></div>
        <div className="panel kpi"><div className="lab">Approved</div><div className="val">{fmt(x.approvedTotal)}</div><div className="sub">Insurer {fmt(x.approvedInsurer)}, customer {fmt(x.approvedCustomer)}</div></div>
        <div className="panel kpi"><div className="lab">Actual cost</div><div className="val">{fmt(x.costTotal)}</div><div className="sub">Labour, materials, parts, expenses</div></div>
        <div className="panel kpi"><div className="lab">{x.revenueIsEstimate ? "Profit on approved" : "Profit"}</div><div className={`val ${x.profit < 0 ? "neg" : ""}`}>{fmt(x.profit)}</div><div className="sub">{x.marginPercent.toFixed(1)}% of income{x.repaintLoss ? `, ${fmt(x.profitAfterRepaints)} after repaints` : ""}</div></div>
      </div>

      {x.bills && x.bills.length > 1 ? <BillProfitTable bills={x.bills} /> : null}
      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1.3fr) minmax(0,1fr)", alignItems: "start" }}>
        <div className="panel">
          <div className="hd"><h3>Approved against actual</h3><div className="r muted sm">Approved is what the job is paid for; actual is what it cost</div></div>
          <table className="t tight">
            <thead><tr><th>Work</th><th className="r">Approved</th><th className="r">Actual cost</th><th className="r">Difference</th></tr></thead>
            <tbody>
              <tr className="sub"><td colSpan={4}>Denting</td></tr>
              {row("Labour, insurance", x.dentingInsurance, null)}
              {row("Labour, personal", x.dentingPersonal, null)}
              {row("Denter pay", null, x.dentingLabour, x.denters || undefined)}
              {row("Denting materials", null, x.dentingMaterials)}
              <tr className="sub"><td colSpan={4}>Painting</td></tr>
              {row("Painting, insurance", x.paintingInsurance, null)}
              {row("Painting, personal", x.paintingPersonal, null)}
              {row("Painter pay", null, x.paintingLabour, `${x.painters || "No painter"}${x.paintedPanels ? `, ${x.paintedPanels} panels` : ""}${x.touchUps ? `, ${x.touchUps} touch-ups` : ""}`)}
              {row("Paint and consumables", null, x.paintMaterials)}
              <tr className="sub"><td colSpan={4}>Insurance other consumables</td></tr>
              {row("Consumables", x.consumablesInsurance, x.consumablesCost, "Includes outside work on the costing sheet")}
              {x.mechanicalApproved || x.mechanicalLabour ? <><tr className="sub"><td colSpan={4}>Mechanical</td></tr>{row("Mechanical", x.mechanicalApproved, x.mechanicalLabour)}</> : null}
              {x.otherLabour ? row("Other labour", null, x.otherLabour) : null}
              <tr className="tot"><td>Labour and materials</td><td className="r">{fmt(x.dentingInsurance + x.dentingPersonal + x.paintingInsurance + x.paintingPersonal + x.consumablesInsurance + x.mechanicalApproved)}</td>
                <td className="r">{fmt(x.labourTotal + x.materialsTotal)}</td><td className={`r ${x.labourMargin < 0 ? "neg" : ""}`}>{fmt(x.labourMargin)}</td></tr>
              <tr className="sub"><td colSpan={4}>Spare parts</td></tr>
              {row("Spare parts", x.partsApproved, x.partsCost, "Approved price against what the parts were bought for")}
            </tbody>
          </table>
        </div>

        <div style={{ display: "grid", gap: 16 }}>
          <div className="panel stmt">
            <div className="hd"><h3>Billed and collected</h3></div>
            <div className="sbody">
              <div className="sline ind"><span>Insurer invoices</span><b>{fmt(x.insurerInvoiced)}</b></div>
              <div className="sline ind"><span>Customer bill</span><b>{fmt(x.customerInvoiced)}</b></div>
              {x.charges ? <div className="sline ind"><span>of which job charges</span><b>{fmt(x.charges)}</b></div> : null}
              {x.deductions ? <div className="sline ind"><span>Insurer deductions</span><b>({fmt(x.deductions)})</b></div> : null}
              {x.discounts ? <div className="sline ind"><span>Discounts and free services</span><b>({fmt(x.discounts)})</b></div> : null}
              <div className="sline total"><span>Income</span><b>{fmt(x.revenue)}</b></div>
              <div className="shd">Received</div>
              <div className="sline ind"><span>Cash</span><b>{fmt(x.receivedCash)}</b></div>
              <div className="sline ind"><span>Cheque</span><b>{fmt(x.receivedCheque)}</b></div>
              <div className="sline ind"><span>Bank and card</span><b>{fmt(x.receivedBank)}</b></div>
              <div className="sline total"><span>Still to collect</span><b className={x.outstanding > 0 ? "neg" : ""}>{fmt(x.outstanding)}</b></div>
            </div>
          </div>
          <div className="panel stmt">
            <div className="hd"><h3>Job expenses</h3></div>
            {x.expenses.length === 0 ? <div className="empty">No expenses recorded against this job.</div> : (
              <table className="t tight"><tbody>
                {x.expenses.map((e, i) => <tr key={i}><td>{e.description}<div className="muted sm">{fmtDate(e.date)}, {e.category}{e.paidTo ? `, paid to ${e.paidTo}` : ""}{e.charge ? `, ${CHARGE[e.charge].toLowerCase()}` : ""}</div></td><td className="r">{fmt(e.amount)}</td></tr>)}
              </tbody></table>
            )}
            <div className="sbody">
              {x.commission ? <div className="sline"><span>Commission{x.commissionTo ? `, ${x.commissionTo}` : ""}</span><b>{fmt(x.commission)}</b></div> : null}
              {x.repaintLoss ? <div className="sline"><span>Repaint loss ({x.repaintJobs.join(", ")})</span><b className="neg">{fmt(x.repaintLoss)}</b></div> : null}
            </div>
          </div>
        </div>
      </div>
    </>
  );
}

/** Finds a job by vehicle or job number and opens its finance view. */
export function FinanceJobFinder() {
  const nav = useNavigate();
  const [q, setQ] = useState("");
  const list = useQuery({ queryKey: ["jobs", "finder", q.trim()], queryFn: () => api.get<Page<JobListItem>>(`/api/jobs?q=${encodeURIComponent(q.trim())}&size=8`), enabled: q.trim().length >= 2 });
  return (
    <div className="custpick" style={{ width: 320 }}>
      <div className="inpicon"><Search size={16} /><input className="inp" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Open a job: vehicle or job number" aria-label="Find a job" /></div>
      {q.trim().length >= 2 && list.data ? <div className="custlist floating">
        {list.data.items.length === 0 ? <div className="muted" style={{ padding: "8px 12px" }}>No job found.</div> : list.data.items.map((j) => (
          <button type="button" key={j.id} onClick={() => nav(`/finance/jobs/${j.id}`)}><b>{j.province} {j.plateNo}, {j.jobNo}</b><span>{j.vehicle}, {j.customer}</span></button>
        ))}
      </div> : null}
    </div>
  );
}

/**
 * Profit on each bill of the job: each claim and the customer's own work. Approved is what the bill is paid for; the cost
 * is that bill's share of what the job really cost. The rows add up to the job.
 */
export function BillProfitTable({ bills }: { bills: BillProfit[] }) {
  const sum = (k: keyof BillProfit) => bills.reduce((a, b) => a + (b[k] as number), 0);
  const approved = sum("approved"), profit = sum("profit");
  return (
    <div className="panel">
      <div className="hd"><h3>Profit on each bill</h3><div className="r muted sm">Parts follow their line; labour as entered per bill; materials and expenses by panels painted</div></div>
      <div className="tw"><table className="t tight">
        <thead><tr><th>Bill</th><th className="r">Panels</th><th className="r">Approved</th><th className="r">Labour</th><th className="r">Materials</th><th className="r">Parts</th><th className="r">Expenses</th><th className="r">Cost</th><th className="r">Profit</th><th className="r">Margin</th></tr></thead>
        <tbody>{bills.map((b) => (
          <tr key={b.bill}><td><BillTag name={b.bill} /></td><td className="r">{fmtPanels(b.panels)}</td><td className="r">{fmt(b.approved)}</td><td className="r">{fmt(b.labour)}</td>
            <td className="r">{fmt(b.materials)}</td><td className="r">{fmt(b.parts)}</td><td className="r">{fmt(b.expenses)}</td><td className="r">{fmt(b.cost)}</td>
            <td className={`r ${b.profit < 0 ? "neg" : ""}`}><b>{fmt(b.profit)}</b></td><td className="r muted">{b.approved ? `${b.marginPercent.toFixed(1)}%` : ""}</td></tr>
        ))}
          <tr className="tot"><td>Job</td><td className="r">{fmtPanels(sum("panels"))}</td><td className="r">{fmt(approved)}</td><td className="r">{fmt(sum("labour"))}</td><td className="r">{fmt(sum("materials"))}</td>
            <td className="r">{fmt(sum("parts"))}</td><td className="r">{fmt(sum("expenses"))}</td><td className="r">{fmt(sum("cost"))}</td>
            <td className={`r ${profit < 0 ? "neg" : ""}`}><b>{fmt(profit)}</b></td><td className="r muted">{approved ? `${(Math.round(profit * 1000 / approved) / 10).toFixed(1)}%` : ""}</td></tr>
        </tbody>
      </table></div>
    </div>
  );
}
