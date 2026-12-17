import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Check, ClipboardCheck, ClipboardX, Hourglass, Mail, MoreHorizontal, Plus, Printer, RotateCcw, Shapes, Trash2 } from "lucide-react";
import { api, ApiError } from "../api";
import type { BodyType, DrPart, Insurer, Job, JobFinance, JobStatus, Person } from "../types";
import { SalvagePanel } from "./Salvage";
import { SuggestInput } from "../Suggest";
import { RepaintSheetPanel } from "./Repaints";
import { CarDiagram, panelName } from "./Panels";
import { BillProfitTable } from "./FinanceJob";
import { DocumentsPanel } from "./Documents";
import { JobInvoiceButton, JobPaymentsTab, seesMoney } from "./Invoices";
import { EstimatePage } from "./Estimate";
import { JobPurchasingPage } from "./Purchasing";
import { WorkOrderPage } from "./WorkOrder";
import { CostingPage } from "./Costing";
import {
  BODY, Chip, Crumbs, Field, JOB_TYPE, Modal, Plate, STAGE, STATUS, can, fmt, fmtDate, fmtDateTime, isTop, jobClaims, toast, todayIso, useMe } from "../ui";

type Tab = "details" | "estimate" | "dr" | "parts" | "work" | "costing" | "repaints" | "photos" | "payments";

/** Which tab a stage on the job card opens. */
const STEP_TAB: Record<string, Tab> = {
  "Check-in": "details", Estimate: "estimate", "Estimate and assessor": "estimate", Parts: "parts", Workshop: "work", Invoice: "payments", Paid: "payments",
};
/** Older links used separate names for some tabs. */
const OLD_TAB: Record<string, Tab> = { checkin: "details", money: "payments", files: "photos" };

export function JobPage() {
  const { id } = useParams();
  const nav = useNavigate();
  const me = useMe();
  const qc = useQueryClient();
  // The open tab and estimate live in the address, so Back, links and a reload all land on the same place.
  const [params, setParams] = useSearchParams();
  const asked = params.get("tab");
  const askedTab = ((asked && OLD_TAB[asked]) ?? asked ?? "estimate") as Tab;
  const estParam = Number(params.get("est")) || null;
  const setTab = (t: Tab, est?: number) => setParams(est ? { tab: t, est: String(est) } : { tab: t }, { replace: !est });
  const [deleteAsk, setDeleteAsk] = useState(false);
  const [repaintAsk, setRepaintAsk] = useState(false);
  const [addMenu, setAddMenu] = useState(false);
  const [moreMenu, setMoreMenu] = useState(false);
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const [claimAsk, setClaimAsk] = useState(false);
  const insurers = useQuery({ queryKey: ["insurers"], queryFn: () => api.get<Insurer[]>("/api/insurers") });
  const addSup = useMutation({
    mutationFn: (x: { paid: boolean; claim?: number }) =>
      api.post<{ id: number; estimateNo: string }>(`/api/jobs/${id}/supplementaries${x.paid ? "?paidByCustomer=true" : x.claim ? `?claim=${x.claim}` : ""}`),
    onSuccess: (r, x) => { toast("g", `${x.paid ? "Customer's own work" : "Supplementary"} ${r.estimateNo} added.`); qc.invalidateQueries({ queryKey: ["job", id] }); setTab("estimate", r.id); },
    onError: (e) => toast("r", (e as Error).message),
  });

  if (job.isLoading) return <div className="loading">Loading...</div>;
  if (job.error || !job.data) return <div className="note r">{(job.error as Error)?.message ?? "Job not found."}</div>;
  const j = job.data;
  const main = j.estimates.find((e) => e.label === "Main");
  const latest = main?.latestRevision ?? null;
  const claims = jobClaims(j, insurers.data);
  const repaintJob = j.jobType === "Repaint";
  // A repaint has no estimate, parts or bill: it opens on its own costing sheet.
  const tab: Tab = repaintJob && ["estimate", "parts", "payments", "dr", "repaints"].includes(askedTab) ? "costing" : askedTab;
  const drCount = j.estimates.filter((e) => e.isDr).reduce((a, e) => a + e.lineCount, 0);
  const tabs: [Tab, string, string | number | null][] = [
    ["details", "Overview", repaintJob || j.inventorySheetAt ? null : "!"],
    ...(repaintJob ? [] : [["estimate", claims.length ? "Claims" : "Estimate", claims.length > 1 ? claims.length : latest ? `rev ${latest}` : null] as [Tab, string, string | number | null]]),
    ...(drCount ? [["dr", "DR", drCount] as [Tab, string, number]] : []),
    ...(j.partLines && !repaintJob ? [["parts", "Parts", j.partLines] as [Tab, string, number]] : []),
    ["work", "Work order", j.sections || null],
    ["costing", repaintJob ? "Repaint costing" : "Costing", null],
    ...(j.repaints.length ? [["repaints", "Repaints", j.repaints.length] as [Tab, string, number]] : []),
    ["photos", "Files", j.documents || null],
    ...((seesMoney(me) || can(me, "ProfitView")) && !repaintJob ? [["payments", "Money", null] as [Tab, string, null]] : []),
  ];
  // Once the work is done or an invoice exists, the main action on the card is the invoice.
  const repaint = j.jobType === "Repaint";
  const billable = j.stage === "Ready" || j.steps.some((s) => s.name === "Invoice" && (s.state === "done" || !!s.label));

  return (
    <>
      <div className="ph">
        <div>
          <Crumbs items={[["Job cards", "/jobs"], [JOB_TYPE[j.jobType]]]} />
          <div className="row" style={{ gap: 16 }}>
            <Plate province={j.vehicle.province} no={j.vehicle.plateNo} size="xl" />
            <div>
              <h1>{j.vehicle.make} {j.vehicle.model}</h1>
              <p className="meta">{j.jobNo}<i>|</i><Link to={`/customers/${j.customer.id}`} style={{ color: "inherit" }}>{j.customer.name}</Link><i>|</i>{j.categories.length > 1 ? <>{j.categories.join(" + ")}<i>|</i></> : null}{j.insurer && j.jobType === "Insurance" ? `${j.insurer.name}${j.claimNo ? `, claim ${j.claimNo}` : ""}` : JOB_TYPE[j.jobType]}
                {claims.filter((c) => c.label !== "Main claim").map((c) => <span key={c.estimateId}><i>|</i>{c.insurer}, claim {c.claimNo}</span>)}
                {j.status === "Closed" || j.status === "Cancelled" ? <> <Chip kind={STATUS[j.status][1]}>{STATUS[j.status][0]}</Chip></> : null}</p>
            </div>
          </div>
        </div>
        <div className="acts">
          {can(me, "EstimatesEdit") && !repaint ? (
            <div className="menuwrap">
              <button className="btn" onClick={() => { setAddMenu(!addMenu); setMoreMenu(false); }} disabled={addSup.isPending} aria-expanded={addMenu}><Plus size={17} />Add estimate</button>
              {addMenu ? <div className="menu" role="menu">
                {claims.length > 1 ? claims.map((c) => (
                  <button key={c.estimateId} role="menuitem" onClick={() => { setAddMenu(false); addSup.mutate({ paid: false, claim: c.estimateId }); }}>
                    <b>Supplementary to {c.label.toLowerCase()}</b><span>{c.insurer}{c.claimNo ? `, ${c.claimNo}` : ""}</span></button>
                )) : <button role="menuitem" onClick={() => { setAddMenu(false); addSup.mutate({ paid: false, claim: claims[0]?.estimateId }); }}><b>Supplementary</b><span>More work for the assessor to approve</span></button>}
                <button role="menuitem" onClick={() => { setAddMenu(false); setClaimAsk(true); }}><b>New insurance claim</b><span>Another claim form for this vehicle, with its own invoice</span></button>
                {claims.length > 0 ? <button role="menuitem" onClick={() => { setAddMenu(false); addSup.mutate({ paid: true }); }}><b>Customer's own work</b><span>Work outside the claims, paid by the customer</span></button> : null}
              </div> : null}
            </div>) : null}
          <div className="menuwrap">
            <button className="btn" onClick={() => { setMoreMenu(!moreMenu); setAddMenu(false); }} aria-expanded={moreMenu}><MoreHorizontal size={17} />More</button>
            {moreMenu ? <div className="menu" role="menu" style={{ right: 0, left: "auto" }}>
              {main ? <button role="menuitem" onClick={() => nav(`/print/estimate/${main.id}`)}><b><Printer size={14} /> Print the estimate</b><span>Main estimate with the latest revision</span></button> : null}
              <button role="menuitem" onClick={() => nav(`/print/work-order/${j.id}`)}><b><Printer size={14} /> Print the work order</b><span>One sheet for each team</span></button>
              {claims.length > 0 || j.insurer ? <button role="menuitem" onClick={() => nav(`/jobs/${j.id}/letters`)}><b><Mail size={14} /> Letters</b><span>Letters to the insurer and the customer</span></button> : null}
              {can(me, "ProfitView") && !repaint ? <button role="menuitem" onClick={() => nav(`/finance/jobs/${j.id}`)}><b>All the figures</b><span>Approved against actual, line by line</span></button> : null}
              {can(me, "JobsCreate") && !repaint && j.status !== "Cancelled" ? <button role="menuitem" onClick={() => { setMoreMenu(false); setRepaintAsk(true); }}><b><RotateCcw size={14} /> Open a repaint</b><span>Paint work done again at the garage's cost, as a sub job</span></button> : null}
              {isTop(me) ? <button role="menuitem" className="danger" onClick={() => { setMoreMenu(false); setDeleteAsk(true); }}><b><Trash2 size={14} /> Delete the job</b><span>Only when nothing is billed or booked to it</span></button> : null}
            </div> : null}
          </div>
          {billable && seesMoney(me) && !repaint ? <JobInvoiceButton job={j} />
            : <button className="btn dark" onClick={() => setTab("work")}><ClipboardCheck size={17} />Work order</button>}
        </div>
      </div>

      <div className="stepline" role="list" aria-label="Where the job is">
        {j.steps.map((s) => {
          const t = STEP_TAB[s.name];
          const warn = s.name === "Check-in" && s.state !== "done";
          return (
            <button type="button" role="listitem" key={s.name} className={`${s.state === "done" ? "done" : s.state === "current" ? "cur" : ""} ${warn ? "warn" : ""} ${t === tab ? "here" : ""}`}
              onClick={() => { if (t && tabs.some(([k]) => k === t)) setTab(t); }} title={s.label ?? undefined}>
              <i>{s.state === "done" ? <Check size={12} strokeWidth={3} /> : warn ? "!" : s.state === "current" ? <Shapes size={11} /> : null}</i>
              <b>{s.name}</b>{s.label || s.state === "current" ? <span>{s.label ?? "Next"}</span> : null}
            </button>
          );
        })}
        {repaint ? null : <div className="stepval"><span>{j.totals.pendingLines === 0 && latest ? "Approved value" : "Value so far"}</span>
          <b>{fmt(j.totals.insurerTotal + j.totals.customerTotal || (latest ? 0 : j.totals.estimateTotal))}</b><span>{j.workDone}% done</span></div>}
      </div>


      {j.repaintOf ? <div className="note a"><RotateCcw size={18} /><div><b>Repaint of <Link to={`/jobs/${j.repaintOf.id}`}>{j.repaintOf.jobNo}</Link>.</b> Done again at the garage's cost: it is never billed and shows as a loss in the profit report. {j.notes}</div></div> : null}
      {j.repaints.length && tab !== "repaints" ? <div className="note a"><RotateCcw size={18} /><div><b>This job has {j.repaints.length === 1 ? "a repaint" : `${j.repaints.length} repaints`}:</b> {j.repaints.map((r, i) => <span key={r.id}>{i ? ", " : ""}{r.jobNo.split("/").pop()}</span>)}. <button className="link" onClick={() => setTab("repaints")}>See the repaints</button></div></div> : null}
      {j.workAllowedBeforeApproval ? (
        <div className="note a"><Hourglass size={18} /><div><b>Working before assessor approval.</b> Allowed by {j.workAllowedBy} ({j.workAllowedHow.toLowerCase()}) on {fmtDateTime(j.workAllowedAt)}.
          {j.totals.pendingLines > 0 ? ` ${j.totals.pendingLines} lines are still waiting for the assessor.` : " All lines are now decided."}</div></div>
      ) : null}

      <div className="panel jobtabs">
        <div className="tabs" role="tablist">
          {tabs.map(([k, label, badge]) => (
            <button key={k} role="tab" aria-selected={tab === k} className={tab === k ? "on" : ""} onClick={() => setTab(k)}>{label}{badge != null ? <em>{badge}</em> : null}</button>
          ))}
        </div>
      </div>
      {tab === "estimate" && (estParam ?? main?.id) ? <EstimatePage key={estParam ?? main!.id} estimateId={estParam ?? main!.id} onPick={(x) => setTab("estimate", x)} /> : null}
      {tab === "parts" ? <JobPurchasingPage id={j.id} /> : null}
      {tab === "work" ? <WorkOrderPage jobId={j.id} /> : null}
      {tab === "costing" ? (repaintJob ? <RepaintSheetPanel jobId={j.id} /> : <CostingPage jobId={j.id} />) : null}
      {tab === "repaints" ? <RepaintsTab job={j} onNew={() => setRepaintAsk(true)} /> : null}
      {tab === "details" ? <DetailsTab job={j} /> : null}
      {tab === "payments" ? <MoneyTab job={j} /> : null}
      {tab === "dr" || tab === "photos" ? (
        <div className="panel">
          {tab === "dr" ? <DrTab job={j} onOpen={(x) => setTab("estimate", x)} /> : null}
          {tab === "photos" ? <div style={{ padding: 16, display: "grid", gap: 14 }}>
            <div className="row"><span className="muted" style={{ flex: 1 }}>Claim forms, the inventory sheet, signed assessor sheets, photos and bills for this job. When the work is done, upload the photos of the finished vehicle as Finish photos.</span></div>
            <DocumentsPanel jobId={j.id} focusTypeId={j.workDone >= 100 ? 7 : undefined} />
          </div> : null}
        </div>
      ) : null}
      {repaintAsk ? <RepaintModal job={j} onClose={() => setRepaintAsk(false)} onDone={() => setTab("repaints")} /> : null}
      {claimAsk ? <ClaimModal job={j} insurers={insurers.data ?? []} onClose={() => setClaimAsk(false)} /> : null}
      {deleteAsk ? <DeleteJobModal job={j} onClose={() => setDeleteAsk(false)} /> : null}
    </>
  );
}

function ClaimModal({ job: j, insurers, onClose }: { job: Job; insurers: Insurer[]; onClose: () => void }) {
  const nav = useNavigate();
  const qc = useQueryClient();
  const [insurerId, setInsurerId] = useState("");
  const [claimNo, setClaimNo] = useState("");
  const policyNo = "";
  const [accident, setAccident] = useState("");
  const [err, setErr] = useState<{ field: string | null; message: string } | null>(null);
  const m = useMutation({
    mutationFn: () => api.post<{ id: number; estimateNo: string }>(`/api/jobs/${j.id}/claims`,
      { insurerId: insurerId ? Number(insurerId) : 0, claimNo, policyNo, accidentDate: accident || null }),
    onSuccess: (r) => { toast("g", `Claim estimate ${r.estimateNo} added.`); qc.invalidateQueries({ queryKey: ["job", String(j.id)] }); nav(`/estimates/${r.id}`); },
    onError: (e) => setErr(e instanceof ApiError ? { field: e.field, message: e.message } : { field: null, message: "Could not add the claim." }),
  });
  const fe = (f: string) => (err?.field === f ? err.message : null);
  return (
    <Modal title="New insurance claim on this job" onClose={onClose}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted" style={{ margin: 0 }}>Use this when the customer brings another claim form for the same vehicle. The claim gets its own estimate, its own assessor visits and its own invoice to the insurer.</p>
        {err && !err.field ? <div className="note r">{err.message}</div> : null}
        <Field label="Insurance company" error={fe("insurerId")}>
          <select className="inp" value={insurerId} onChange={(e) => setInsurerId(e.target.value)}>
            <option value="">Choose</option>{insurers.filter((i) => i.isActive).map((i) => <option key={i.id} value={i.id}>{i.name}</option>)}
          </select></Field>
        <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
          <Field label="Claim or BL number" error={fe("claimNo")}><input className="inp" value={claimNo} onChange={(e) => setClaimNo(e.target.value)} /></Field>
        </div>
        <Field label="Accident date" error={fe("accidentDate")}><input className="inp" type="date" max={todayIso()} value={accident} onChange={(e) => setAccident(e.target.value)} /></Field>
        <div className="row" style={{ justifyContent: "flex-end" }}>
          <button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={m.isPending} onClick={() => m.mutate()}>{m.isPending ? "Adding..." : "Add claim"}</button>
        </div>
      </div>
    </Modal>
  );
}

/**
 * Opens a repaint as a sub job of this one. No estimate: the panels to paint again are picked on the diagram. It can only
 * start once this job's costing sheet is entered, so the painters who bear the cost are known.
 */
function RepaintModal({ job, onClose, onDone }: { job: Job; onClose: () => void; onDone: () => void }) {
  const qc = useQueryClient();
  const [note, setNote] = useState("");
  const [panels, setPanels] = useState<string[]>([]);
  const [err, setErr] = useState<ApiError | null>(null);
  const m = useMutation({
    mutationFn: () => api.post<{ id: number }>(`/api/jobs/${job.id}/repaint`, { note, panels }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["job", String(job.id)] }); qc.invalidateQueries({ queryKey: ["jobs"] }); toast("g", "Repaint opened under this job."); onDone(); onClose(); },
    onError: (e) => setErr(e as ApiError),
  });
  const pick = (id: string) => {
    if (["windscreen", "rearglass", "fwindow", "rwindow", "headlamp", "taillamp"].includes(id.split("_")[0])) return;
    setPanels((p) => (p.includes(id) ? p.filter((x) => x !== id) : [...p, id]));
  };
  const n = job.repaints.length + 1;
  return (
    <Modal title={`Open repaint R${n}`} onClose={onClose} width={720}>
      <div style={{ display: "grid", gap: 12 }}>
        <p className="muted" style={{ margin: 0 }}>Paint work done again at the garage's cost, kept under this job as {job.jobNo}/R{n}. It is never billed and the painter is not paid for it. Its own costing sheet records the materials, and the workshop manager or owner decides how much the painters of this job bear.</p>
        <div className="grid" style={{ gridTemplateColumns: "minmax(0, 1.2fr) minmax(0, 1fr)", gap: 14, alignItems: "start" }}>
          <div style={{ height: 340, border: "1px solid var(--line)", borderRadius: 8, padding: 6 }}>
            <CarDiagram body={job.bodyType} marks={Object.fromEntries(panels.map((p) => [p, "Paint" as const]))} onPick={pick} />
          </div>
          <div style={{ display: "grid", gap: 10 }}>
            <Field label="Panels to paint again" error={err?.field === "panels" ? err.message : null}>
              <div className="muted sm">{panels.length ? panels.map(panelName).join(", ") : "Tap the panels on the diagram."}</div></Field>
            <Field label="What is being redone" error={err?.field === "notes" ? err.message : null}><textarea className="inp" rows={4} value={note} onChange={(e) => setNote(e.target.value)} placeholder="Colour mismatch after delivery" /></Field>
          </div>
        </div>
        {err && !["panels", "notes"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={!note.trim() || !panels.length || m.isPending} onClick={() => m.mutate()}>Open repaint</button></div>
      </div>
    </Modal>
  );
}

/** The repaints done under this job, each with its panels and its own costing sheet. */
function RepaintsTab({ job, onNew }: { job: Job; onNew: () => void }) {
  const me = useMe();
  const [open, setOpen] = useState<number | null>(job.repaints.length === 1 ? job.repaints[0].id : null);
  const seesSheet = can(me, "CostSheetEnter") || can(me, "JobAmountsSet") || can(me, "ProfitView");
  return (
    <div style={{ display: "grid", gap: 14 }}>
      {job.repaints.map((r) => (
        <div key={r.id} className="panel">
          <div className="hd"><h3>{r.jobNo.split("/").pop()} <span className="muted" style={{ fontWeight: 400 }}>{r.jobNo}</span></h3>
            <div className="r row" style={{ gap: 8 }}><Chip kind={r.status === "Closed" ? "g" : r.status === "Cancelled" ? "n" : "a"}>{STATUS[r.status]}</Chip>
              <Link className="btn sm" to={`/jobs/${r.id}?tab=work`}>Work order</Link>
              {seesSheet ? <button className="btn sm" onClick={() => setOpen(open === r.id ? null : r.id)}>{open === r.id ? "Hide costing" : "Costing sheet"}</button> : null}</div></div>
          <div className="grid" style={{ gridTemplateColumns: "220px minmax(0, 1fr)", gap: 16, padding: "4px 20px 16px", alignItems: "center" }}>
            <div style={{ height: 160 }}><CarDiagram body={job.bodyType} marks={Object.fromEntries(r.panels.map((p) => [p, "Paint" as const]))} /></div>
            <div><b>{r.panels.map(panelName).join(", ")}</b><div style={{ marginTop: 6 }}>{r.notes}</div><div className="muted sm" style={{ marginTop: 4 }}>Opened {fmtDateTime(r.openedAt)}</div></div>
          </div>
          {open === r.id ? <div style={{ borderTop: "1px solid var(--line)", padding: 12 }}><RepaintSheetPanel jobId={r.id} /></div> : null}
        </div>
      ))}
      {can(me, "JobsCreate") && job.status !== "Cancelled" ? <button className="btn" style={{ justifySelf: "start" }} onClick={onNew}><RotateCcw size={16} />Open another repaint</button> : null}
    </div>
  );
}

/** Every DR and TR part on the job in one place, from the assessor's mark to the purchase. */
function DrTab({ job: j, onOpen }: { job: Job; onOpen: (estimateId: number) => void }) {
  const q = useQuery({ queryKey: ["job-dr", String(j.id)], queryFn: () => api.get<DrPart[]>(`/api/jobs/${j.id}/dr`) });
  const rows = q.data ?? [];
  const open = rows.filter((r) => !r.decided).length;
  const dr = j.estimates.find((e) => e.isDr);
  return (
    <div>
      <div className="row" style={{ padding: "12px 16px" }}>
        <span className="muted" style={{ flex: 1 }}>Parts the assessor marked DR or TR. The technicians take them off, the assessor checks them and decides each one on the DR supplementary. {open ? <b>No invoice can be made until all are decided.</b> : null}</span>
        {dr ? <button className="btn sm" onClick={() => onOpen(dr.id)}>Open DR supplementary</button> : null}
      </div>
      {q.isLoading ? <div className="loading">Loading...</div> : rows.length === 0 ? <div className="empty">No DR parts on this job.</div> : (
        <div className="tw"><table className="t">
          <thead><tr><th>Part</th><th>Code</th><th>Marked</th><th>From</th><th>Assessor's decision</th><th className="r">Allowed</th><th>Buying</th></tr></thead>
          <tbody>{rows.map((r) => (
            <tr key={r.lineId} className={r.decided ? "" : "drrow"}>
              <td><b>{r.description}</b></td>
              <td><span className="cd c-a">{r.report}</span></td>
              <td className="muted">{r.markedOn ? fmtDate(r.markedOn) : ""}</td>
              <td className="muted">{r.from}</td>
              <td>{r.decided ? r.status : <Chip kind="a">{r.status}</Chip>}</td>
              <td className="r"><b>{r.allowed != null ? fmt(r.allowed) : ""}</b></td>
              <td>{r.received ? <Chip kind="g">Received</Chip> : r.bought ? <Chip kind="g">Bought</Chip> : r.decided && r.allowed != null ? <span className="muted">To buy</span> : ""}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
    </div>
  );
}

function DetailsTab({ job: j }: { job: Job }) {
  const repaint = j.jobType === "Repaint";
  return (
    <div style={{ display: "grid", gap: 16 }}>
      {repaint ? null : (
        <div className={`panel checkin ${j.inventorySheetAt ? "" : "warn"}`}>
          {j.inventorySheetAt ? <Check size={18} /> : <ClipboardX size={18} />}
          <div style={{ flex: 1 }}><b>{j.inventorySheetAt ? "Checked in" : "Check-in is not complete"}</b>
            <div className="muted sm">{j.inventorySheetAt ? `Signed inventory sheet attached ${fmtDateTime(j.inventorySheetAt)}` : "The signed inventory sheet is not attached yet"}
              {`. Service advisor: ${j.advisorName ?? "not chosen"}.`}{j.mileageIn != null ? ` Mileage in ${fmt(j.mileageIn)} km.` : ""}</div></div>
          <Link className="btn sm" to={`/print/inventory-sheet/${j.id}`}><Printer size={15} />Inventory sheet</Link>
          <Link className={`btn sm ${j.inventorySheetAt ? "" : "pri"}`} to={`/jobs/${j.id}/check-in`}>{j.inventorySheetAt ? "Check-in papers" : "Complete check-in"}</Link>
        </div>
      )}
      <div className="panel" style={{ padding: 16 }}>
        <Details job={j} />
      </div>
      {repaint ? null : <PartiesPanel job={j} />}
      {repaint ? null : <SalvagePanel job={{ id: j.id, jobNo: j.jobNo }} />}
    </div>
  );
}

/**
 * Who pays the customer's bill when it is not the customer (a company, a rent a car), and the agent who brought the job
 * with the commission agreed. The commission is owed to him until paid as a Commission expense on this job.
 */
function PartiesPanel({ job: j }: { job: Job }) {
  const me = useMe();
  const qc = useQueryClient();
  const money = can(me, "MoneyView") || can(me, "ProfitView");
  const [edit, setEdit] = useState(false);
  const [f, setF] = useState({ billTo: j.billTo, agentName: j.agentName, agentCommission: j.agentCommission != null ? String(j.agentCommission) : "" });
  const [err, setErr] = useState<ApiError | null>(null);
  const save = useMutation({
    mutationFn: () => api.put(`/api/jobs/${j.id}/parties`, { billTo: f.billTo, agentName: f.agentName, agentCommission: money ? (f.agentCommission ? Number(f.agentCommission) : null) : j.agentCommission }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["job", String(j.id)] }); toast("g", "Saved."); setEdit(false); setErr(null); },
    onError: (e) => setErr(e as ApiError),
  });
  if (!edit) return (
    <div className="panel" style={{ padding: "14px 16px" }}>
      <div className="row" style={{ justifyContent: "space-between", alignItems: "flex-start" }}>
        <div className="grid" style={{ gridTemplateColumns: "repeat(auto-fit, minmax(180px, 1fr))", gap: 10, flex: 1 }}>
          <div><div className="muted sm">Customer bill goes to</div><b>{j.billTo || j.customer.name}</b>{j.billTo ? <div className="muted sm">For {j.customer.name}</div> : null}</div>
          <div><div className="muted sm">Agent</div><b>{j.agentName || "-"}</b>{money && j.agentCommission ? <div className="muted sm">Commission {fmt(j.agentCommission)}</div> : null}</div>
        </div>
        {can(me, "JobsEdit") ? <button className="btn sm" onClick={() => setEdit(true)}>Change</button> : null}
      </div>
    </div>
  );
  return (
    <div className="panel" style={{ padding: 16, display: "grid", gap: 10 }}>
      <div className="grid" style={{ gridTemplateColumns: "repeat(auto-fit, minmax(200px, 1fr))", gap: 10 }}>
        <Field label="Customer bill goes to" error={err?.field === "billTo" ? err.message : null}><SuggestInput field="job.billTo" className="inp" value={f.billTo} onChange={(v) => setF({ ...f, billTo: v })} placeholder={`Empty: ${j.customer.name}`} /></Field>
        <Field label="Agent who brought the job" error={err?.field === "agentName" ? err.message : null}><SuggestInput field="job.agent" className="inp" value={f.agentName} onChange={(v) => setF({ ...f, agentName: v })} /></Field>
        {money ? <Field label="Commission agreed" error={err?.field === "agentCommission" ? err.message : null}><input className="inp" inputMode="decimal" value={f.agentCommission} onChange={(e) => setF({ ...f, agentCommission: e.target.value.replace(/[^0-9.]/g, "") })} /></Field> : null}
      </div>
      {err && !["billTo", "agentName", "agentCommission"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
      <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={() => setEdit(false)}>Cancel</button><button className="btn pri" disabled={save.isPending} onClick={() => save.mutate()}>Save</button></div>
    </div>
  );
}

/** Money on the job: the invoices and payments, and for the owner what each bill makes. */
function MoneyTab({ job: j }: { job: Job }) {
  const me = useMe();
  const profit = can(me, "ProfitView");
  const f = useQuery({ queryKey: ["finance-job", String(j.id)], queryFn: () => api.get<JobFinance>(`/api/finance/jobs/${j.id}`), enabled: profit });
  const x = f.data;
  return (
    <div style={{ display: "grid", gap: 16 }}>
      {seesMoney(me) ? <div className="panel"><div className="hd"><h3>Invoices and payments</h3></div><JobPaymentsTab job={j} /></div> : null}
      {profit && x ? <>
        <div className="grid kpis">
          <div className="panel kpi"><div className="lab">Approved</div><div className="val">{fmt(x.approvedTotal)}</div><div className="sub">Insurer {fmt(x.approvedInsurer)}, customer {fmt(x.approvedCustomer)}</div></div>
          <div className="panel kpi"><div className="lab">Cost so far</div><div className="val">{fmt(x.costTotal)}</div><div className="sub">Labour {fmt(x.labourTotal)}, materials {fmt(x.materialsTotal)}, parts {fmt(x.partsCost)}</div></div>
          <div className="panel kpi"><div className="lab">{x.revenueIsEstimate ? "Profit on approved" : "Profit"}</div><div className={`val ${x.profit < 0 ? "neg" : ""}`}>{fmt(x.profit)}</div><div className="sub">{x.marginPercent.toFixed(1)}% of income</div></div>
          <div className="panel kpi"><div className="lab">Still to collect</div><div className={`val ${x.outstanding > 0 ? "neg" : ""}`}>{fmt(x.outstanding)}</div><div className="sub">Received {fmt(x.received)}</div></div>
        </div>
        {x.bills && x.bills.length > 1 ? <BillProfitTable bills={x.bills} /> : null}
        <div className="row"><span className="muted" style={{ flex: 1 }}>{x.costTotal === 0 ? "Costs show here once parts are bought and the costing sheet is locked." : "Cost is what is booked so far: bought parts, and labour and materials from the locked costing sheet."}</span>
          <Link className="btn sm" to={`/finance/jobs/${j.id}`}>All the figures</Link></div>
      </> : null}
    </div>
  );
}

/** Owner only. A job with money on it can't be deleted; the server says what has to be reversed first. */
function DeleteJobModal({ job: j, onClose }: { job: Job; onClose: () => void }) {
  const nav = useNavigate();
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  const del = useMutation({
    mutationFn: () => api.post(`/api/jobs/${j.id}/delete`, { reason }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["jobs"] }); qc.invalidateQueries({ queryKey: ["home"] }); toast("g", `Job ${j.jobNo} deleted.`); nav("/jobs"); },
    onError: (e) => toast("r", (e as Error).message),
  });
  return (
    <Modal title={`Delete job ${j.jobNo}`} onClose={onClose} width={480}>
      <div style={{ display: "grid", gap: 12 }}>
        <p>The job is taken off every list. It is kept in the background for the audit, and its number is not used again. A job that has been invoiced, paid, or has shop bills, stock or pay booked to it can't be deleted until those are cancelled or reversed.</p>
        <Field label="Why is it deleted?"><input className="inp" autoFocus value={reason} onChange={(e) => setReason(e.target.value)} placeholder="For example, opened twice by mistake" /></Field>
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Keep the job</button>
          <button className="btn danger" disabled={!reason.trim() || del.isPending} onClick={() => del.mutate()}><Trash2 size={16} />Delete job</button></div>
      </div>
    </Modal>
  );
}

function Details({ job: j }: { job: Job }) {
  const me = useMe();
  const qc = useQueryClient();
  const [edit, setEdit] = useState(false);
  const insurers = useQuery({ queryKey: ["insurers"], queryFn: () => api.get<Insurer[]>("/api/insurers"), enabled: edit });
  const people = useQuery({ queryKey: ["people"], queryFn: () => api.get<Person[]>("/api/people"), enabled: edit });
  const blank = { insurerId: "", claimNo: "", policyNo: "", accidentDate: "", mileageIn: "", notes: "", bodyType: j.bodyType as BodyType, status: j.status as JobStatus, promisedOn: "", advisorId: "", assessorName: "" };
  const [form, setForm] = useState(blank);
  const [err, setErr] = useState<ApiError | null>(null);
  const start = () => {
    setForm({ insurerId: j.insurer ? String(j.insurer.id) : "", claimNo: j.claimNo, policyNo: j.policyNo, accidentDate: j.accidentDate ?? "",
      mileageIn: j.mileageIn?.toString() ?? "", notes: j.notes, bodyType: j.bodyType, status: j.status, promisedOn: j.promisedOn ?? "",
      advisorId: j.advisorId?.toString() ?? "", assessorName: j.assessorName });
    setErr(null);
    setEdit(true);
  };
  const save = useMutation({
    mutationFn: () => api.put<Job>(`/api/jobs/${j.id}`, {
      version: j.version, insurerId: form.insurerId ? Number(form.insurerId) : null, claimNo: form.claimNo, policyNo: form.policyNo,
      accidentDate: form.accidentDate || null, mileageIn: form.mileageIn ? Number(form.mileageIn) : null, notes: form.notes, bodyType: form.bodyType, status: form.status,
      promisedOn: form.promisedOn || null, advisorId: form.advisorId ? Number(form.advisorId) : null, assessorName: form.assessorName,
    }),
    onSuccess: (data) => { qc.setQueryData(["job", String(j.id)], data); qc.invalidateQueries({ queryKey: ["jobs"] }); qc.invalidateQueries({ queryKey: ["home"] }); qc.invalidateQueries({ queryKey: ["activity"] }); setEdit(false); toast("g", "Job details saved."); },
    onError: (e) => setErr(e as ApiError),
  });
  const f = (k: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) => setForm({ ...form, [k]: e.target.value });

  if (!edit) return (
    <div>
      <div className="row" style={{ justifyContent: "space-between", marginBottom: 10 }}><b>Job details</b>
        {can(me, "JobsEdit") ? <button className="btn sm" onClick={start}>Edit</button> : null}</div>
      <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 24 }}>
        <dl className="kv">
          <dt>Customer</dt><dd><Link to={`/customers/${j.customer.id}`}><b>{j.customer.name}</b></Link><br />{j.customer.phone}</dd>
          <dt>Insurer</dt><dd>{j.insurer?.name ?? "None"}</dd>
          <dt>Claim number</dt><dd>{j.claimNo || "-"}</dd>
          <dt>Accident date</dt><dd>{fmtDate(j.accidentDate) || "-"}</dd>
        </dl>
        <dl className="kv">
          <dt>Vehicle in</dt><dd>{fmtDateTime(j.vehicleInAt)}</dd>
          <dt>Mileage in</dt><dd>{j.mileageIn != null ? `${fmt(j.mileageIn)} km` : "-"}</dd>
          <dt>Service advisor</dt><dd>{j.advisorName ?? "-"}</dd>
          <dt>Promised delivery</dt><dd>{fmtDate(j.promisedOn) || "-"}</dd>
          <dt>Stage</dt><dd><Chip kind={STAGE[j.stage][1]}>{STAGE[j.stage][0]}</Chip> <Chip kind={STATUS[j.status][1]}>{STATUS[j.status][0]}</Chip></dd>
          <dt>Customer says</dt><dd style={{ whiteSpace: "pre-wrap" }}>{j.notes || "-"}</dd>
        </dl>
      </div>
    </div>
  );
  const fe = (k: string) => (err?.field === k ? err.message : null);
  return (
    <div style={{ display: "grid", gap: 12 }}>
      <b>Edit job details</b>
      {err && !err.field ? <div className="note r">{err.message}</div> : null}
      <div className="grid" style={{ gridTemplateColumns: "1fr 1fr 1fr", gap: 12 }}>
        <Field label="Status" error={fe("status")}><select className="inp" value={form.status} onChange={f("status")}>{(Object.keys(STATUS) as JobStatus[]).map((s) => <option key={s} value={s}>{STATUS[s][0]}</option>)}</select></Field>
        {j.jobType !== "Mechanical" ? <>
          <Field label="Insurer" error={fe("insurerId")}><select className="inp" value={form.insurerId} onChange={f("insurerId")}><option value="">None</option>
            {insurers.data?.map((i) => <option key={i.id} value={i.id}>{i.name}</option>)}</select></Field>
          <Field label="Claim number"><input className="inp" value={form.claimNo} onChange={f("claimNo")} /></Field>
          <Field label="Accident date" error={fe("accidentDate")}><input className="inp" type="date" max={todayIso()} value={form.accidentDate} onChange={f("accidentDate")} /></Field>
        </> : null}
        <Field label="Service advisor" error={fe("advisorId")}><select className="inp" value={form.advisorId} onChange={f("advisorId")}><option value="">None</option>
          {people.data?.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</select></Field>
        <Field label="Promised delivery" error={fe("promisedOn")}><input className="inp" type="date" value={form.promisedOn} onChange={f("promisedOn")} /></Field>
        <Field label="Mileage in (km)" error={fe("mileageIn")}><input className="inp" inputMode="numeric" value={form.mileageIn} onChange={f("mileageIn")} /></Field>
        <Field label="Body type"><select className="inp" value={form.bodyType} onChange={f("bodyType")}>{(Object.keys(BODY) as BodyType[]).map((b) => <option key={b} value={b}>{BODY[b]}</option>)}</select></Field>
      </div>
      <Field label="What the customer says"><textarea className="inp" rows={3} value={form.notes} onChange={f("notes")} /></Field>
      <div className="row"><button className="btn" onClick={() => setEdit(false)}>Cancel</button><button className="btn pri" disabled={save.isPending} onClick={() => save.mutate()}>Save details</button></div>
    </div>
  );
}
