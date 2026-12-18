import { useEffect, useState, type ReactNode } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate, useParams } from "react-router-dom";
import { CalendarClock, Check, Hammer, Info, ListChecks, Package, Printer, ShoppingCart, SprayCan, Trash2, Users, Wrench } from "lucide-react";
import { api, ApiError } from "../api";
import type { Employee, Job, SectionStatus, WorkOrder, WorkSection, WorkSectionView, WorkTask } from "../types";
import { Avatar, BillTag, Crumbs, Field, Modal, PANEL_WORK, Plate, SECTION_STATUS, TRADE, WORK_SECTION, can, fmt, fmtDate, fmtDateTime, fmtPanels, toast, useMe } from "../ui";
import { JobBar } from "../JobBar";

const ALL: WorkSection[] = ["Denting", "Painting", "SpareParts", "Mechanical", "Misc"];
export const SECTION_ICON: Record<WorkSection, ReactNode> = {
  Denting: <Hammer size={20} />, Painting: <SprayCan size={20} />, SpareParts: <ShoppingCart size={20} />, Mechanical: <Wrench size={20} />, Misc: <Package size={20} />,
};
const PILL: Record<SectionStatus, [string, string]> = {
  NotStarted: ["Waiting", "n"], InProgress: ["In progress", "b"], Done: ["Done", "g"], QcPassed: ["Done", "g"],
};

/** Those who type the costing sheet or set job pay see the painter's money; everyone else sees the panels only. */
const seesPay = (me: ReturnType<typeof useMe>) => can(me, "JobAmountsSet") || can(me, "CostSheetEnter");

/** With jobId the page sits inside the job page, without its own header. */
export function WorkOrderPage({ jobId }: { jobId?: number } = {}) {
  const params = useParams();
  const id = jobId != null ? String(jobId) : params.id;
  const embedded = jobId != null;
  const nav = useNavigate();
  const me = useMe();
  const qc = useQueryClient();
  const editable = can(me, "WorkOrdersEdit");
  const [picking, setPicking] = useState(false);
  const [painting, setPainting] = useState(false);
  const [printMenu, setPrintMenu] = useState(false);
  const [editing, setEditing] = useState<number | null>(null);
  const wo = useQuery({ queryKey: ["work-order", id], queryFn: () => api.get<WorkOrder>(`/api/jobs/${id}/work-order`) });
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const staff = useQuery({ queryKey: ["employees"], queryFn: () => api.get<Employee[]>("/api/employees") });
  const setSections = useMutation({
    mutationFn: (sections: WorkSection[]) => api.put<WorkOrder>(`/api/jobs/${id}/work-order/sections`, { sections }),
    onSuccess: (d) => { qc.setQueryData(["work-order", id], d); qc.invalidateQueries({ queryKey: ["job", id] }); toast("g", "Sections saved."); },
    onError: (e) => toast("r", (e as Error).message),
  });

  if (wo.isLoading) return <div className="loading">Loading...</div>;
  if (!wo.data) return <div className="note r">{(wo.error as Error)?.message ?? "Not found."}</div>;
  const w = wo.data;
  const have = w.sections.map((s) => s.section);
  const cols = Math.min(Math.max(w.sections.length, 3), 4);
  const edit = w.sections.find((s) => s.id === editing);
  const many = w.bills.length > 1;

  const intro = w.sections.length === 0 ? "Choose the sections this job needs."
    : `${w.sections.length} ${w.sections.length === 1 ? "section" : "sections"}, filled from the estimates${w.revisionNo ? ` (main claim revision ${w.revisionNo})` : ""}. Tick each line as it is done.`;
  return (
    <>
      {embedded ? null : <JobBar jobId={id} />}
      <div className={embedded ? "subbar" : "ph"}>{embedded ? <span className="muted">{intro}</span> : <div>
        <Crumbs items={[["Job cards", "/jobs"], [w.jobNo, `/jobs/${w.jobId}`], ["Work order"]]} />
        <div className="row" style={{ gap: 12 }}><h1>Work order {w.jobNo}</h1><Plate province={w.province} no={w.plateNo} size="lg" /></div>
        <p>{w.vehicle}. {intro}</p></div>}
        <div className="acts">
          <div className="menuwrap">
            <button className="btn" onClick={() => setPrintMenu(!printMenu)} aria-expanded={printMenu}><Printer size={17} />Print</button>
            {printMenu ? <div className="menu" role="menu">
              <button role="menuitem" onClick={() => nav(`/print/work-order/${w.jobId}`)}><b>Work order sheets</b><span>One sheet for each team, with the bill of every line</span></button>
              {can(me, "CostSheetEnter") || can(me, "CostSheetLock") ? <button role="menuitem" onClick={() => nav(`/print/costing/${w.jobId}`)}><b>Blank costing sheet</b><span>For the store keeper and workshop manager to fill in</span></button> : null}
            </div> : null}
          </div>
          {editable ? <button className="btn dark" onClick={() => setPicking(true)}><ListChecks size={17} />Choose sections</button> : null}
        </div></div>
      {job.data ? <EarlyStart job={job.data} /> : null}
      {many ? (
        <div className="billbar"><span>This job has {w.bills.length} bills. Each line shows which one it belongs to:</span>
          {w.bills.map((b) => <BillTag key={b} name={b} />)}</div>
      ) : null}

      {w.sections.length === 0 ? <div className="panel empty">No sections yet. {editable ? "Use Choose sections to open the ones this job needs." : "The workshop manager opens them."}</div> : (
        <div className="grid" style={{ gridTemplateColumns: `repeat(${cols}, minmax(0, 1fr))`, alignItems: "stretch" }}>
          {w.sections.map((s) => <SectionCard key={s.id} s={s} wo={w} many={many} onEdit={editable ? () => setEditing(s.id) : undefined} onPaint={() => setPainting(true)} />)}
        </div>
      )}

      {w.promisedOn || w.jobNotes ? (
        <div className="panel row" style={{ padding: "14px 18px", gap: 14, flexWrap: "wrap" }}>
          {w.jobNotes ? <span style={{ flex: 1 }}><b>Customer says:</b> {w.jobNotes}</span> : <span style={{ flex: 1 }} />}
          {w.promisedOn ? <span className="note b" style={{ padding: "8px 12px" }}><CalendarClock size={17} />Customer needs the vehicle by {fmtDate(w.promisedOn)}</span> : null}
        </div>
      ) : null}

      {picking ? (
        <Modal title="Sections on this work order" onClose={() => setPicking(false)} width={440}>
          <div style={{ display: "grid", gap: 10 }}>
            <p className="muted">A section that has started can't be removed.{w.hasParts ? "" : " There are no spare parts on this job's estimates, so the job goes ahead without a spare parts section."}</p>
            {ALL.filter((s) => s !== "SpareParts" || w.hasParts || have.includes(s)).map((s) => (
              <label key={s} className="pick">
                <input type="checkbox" checked={have.includes(s)} disabled={setSections.isPending}
                  onChange={(e) => setSections.mutate(e.target.checked ? [...have, s] : have.filter((x) => x !== s))} />
                <span className="tile sm">{SECTION_ICON[s]}</span>{WORK_SECTION[s]}
              </label>
            ))}
          </div>
        </Modal>
      ) : null}
      {painting ? <PaintSheetModal wo={w} onClose={() => setPainting(false)} /> : null}
      {edit ? <SectionEditor s={edit} wo={w} staff={staff.data ?? []} onClose={() => setEditing(null)} /> : null}
    </>
  );
}

/**
 * Starting work before the assessor's approval. Whoever handles the job asks, writing down whose word it is; the
 * workshop manager or the owner approves or declines. Once the assessor decides every line, it clears by itself.
 */
function EarlyStart({ job: j }: { job: Job }) {
  const me = useMe();
  const qc = useQueryClient();
  const decides = can(me, "WorkBeforeApproval");
  const asks = can(me, "JobsEdit");
  const [by, setBy] = useState("");
  const [how, setHow] = useState("By phone");
  const m = useMutation({
    mutationFn: (x: { allowed: boolean; decline?: boolean }) => api.post<Job>(`/api/jobs/${j.id}/work-before-approval`,
      { version: j.version, allowed: x.allowed, decline: !!x.decline, allowedBy: by, how }),
    onSuccess: (d, x) => {
      qc.setQueryData(["job", String(j.id)], d);
      for (const k of ["work-order", "home", "activity", "jobs"]) qc.invalidateQueries({ queryKey: [k] });
      toast("g", x.decline ? "Request declined." : !x.allowed ? "Done." : decides ? "Work can start." : "Asked. The workshop manager or owner decides.");
    },
    onError: (e) => toast("r", (e as Error).message),
  });
  const main = j.estimates.find((e) => e.label === "Main");
  const claimJob = j.jobType === "Insurance" || j.estimates.some((e) => e.isClaim);
  const waiting = claimJob && (!main?.latestRevision || j.totals.pendingLines > 0);
  if (!claimJob || j.status === "Closed" || j.status === "Cancelled") return null;

  if (j.workAllowedBeforeApproval) return (
    <div className="note r row" style={{ justifyContent: "space-between", flexWrap: "wrap" }}>
      <span><b>Working before the assessor's approval.</b> On the word of {j.workAllowedBy} ({j.workAllowedHow.toLowerCase()}), allowed {fmtDateTime(j.workAllowedAt)}.
        {j.totals.pendingLines ? ` ${j.totals.pendingLines} ${j.totals.pendingLines === 1 ? "line is" : "lines are"} still with him and marked waiting.` : ""}</span>
      {decides ? <button className="btn sm" disabled={m.isPending} onClick={() => m.mutate({ allowed: false })}>Stop</button> : null}
    </div>
  );
  if (!waiting) return null;
  if (j.workRequestedAt) return (
    <div className="panel early">
      <div style={{ flex: 1 }}><b>Asked to start before the assessor's approval</b>
        <div className="muted sm">{j.workRequestedBy ?? "Someone"} asked {fmtDateTime(j.workRequestedAt)}, on the word of {j.workAllowedBy} ({j.workAllowedHow.toLowerCase()}).{decides ? "" : " Waiting for the workshop manager or the owner."}</div></div>
      {decides ? <>
        <button className="btn sm" disabled={m.isPending} onClick={() => m.mutate({ allowed: false, decline: true })}>Decline</button>
        <button className="btn sm pri" disabled={m.isPending} onClick={() => m.mutate({ allowed: true })}>Approve, start work</button>
      </> : j.workRequestedBy === me.displayName ? <button className="btn sm" disabled={m.isPending} onClick={() => m.mutate({ allowed: false })}>Withdraw</button> : null}
    </div>
  );
  if (!asks && !decides) return null;
  return (
    <div className="panel early">
      <div style={{ flex: 1, minWidth: 240 }}><b>Waiting for the assessor</b>
        <div className="muted sm">If the assessor says work can start before his revision, write whose word it is. {decides ? "You can allow it here." : "The workshop manager or the owner approves it."}</div></div>
      <Field label="On whose word"><input className="inp" value={by} placeholder="Mr. K. Fernando, assessor" onChange={(e) => setBy(e.target.value)} /></Field>
      <Field label="How"><select className="inp" value={how} onChange={(e) => setHow(e.target.value)}><option>By phone</option><option>In person</option><option>By message</option></select></Field>
      <button className="btn pri" style={{ alignSelf: "flex-end" }} disabled={m.isPending || !by.trim()} onClick={() => m.mutate({ allowed: true })}>{decides ? "Allow work to start" : "Ask to start"}</button>
    </div>
  );
}

function SectionCard({ s, wo, many, onEdit, onPaint }: { s: WorkSectionView; wo: WorkOrder; many: boolean; onEdit?: () => void; onPaint: () => void }) {
  const me = useMe();
  const money = seesPay(me);
  const facts: [string, ReactNode][] = [];
  if (s.section === "Denting" && s.jigMounting != null) facts.push(["Jig mounting", s.jigMounting ? "Yes" : "No"]);
  if (s.section === "SpareParts") facts.push(["Insurer approved", fmt(s.approvedValue)]);
  else if (s.section === "Misc") facts.push(["Approved", fmt(s.approvedValue)]);
  if (money && s.section !== "SpareParts") {
    const total = s.labour.reduce((a, l) => a + l.amount, 0);
    facts.push(["Labour", s.labour.length ? fmt(total) : s.jobAmount != null ? fmt(s.jobAmount) : s.section === "Painting" ? "No paint lines" : "On the costing sheet"]);
  }
  if (s.qcAt) facts.push(["Checked", fmtDateTime(s.qcAt)]);
  else if (s.startedAt) facts.push(["Started", fmtDateTime(s.startedAt)]);

  return (
    <div className="panel wocard">
      <div className="wohd">
        <span className="tile">{SECTION_ICON[s.section]}</span>
        <div style={{ flex: 1 }}><b>{WORK_SECTION[s.section]}</b><span>Sub-number -{s.code}</span></div>
        {onEdit ? <button className="btn sm" onClick={onEdit}><Users size={15} />Team</button> : null}
      </div>
      <div className="wobody">
        <div className="row" style={{ justifyContent: "space-between" }}><span className={`chip c-${PILL[s.status][1]}`}>{PILL[s.status][0]}</span><b>{s.progress}%</b></div>
        <div className="bar" style={{ margin: "10px 0 14px" }}><i style={{ width: `${s.progress}%` }} /></div>
        {s.assignments.length === 0 ? <div className="muted" style={{ marginBottom: 10 }}>No one assigned yet.</div> : s.assignments.map((a) => (
          <div key={a.employeeId} className="person"><Avatar name={a.name} size={34} /><div><b>{a.name}</b><span>{TRADE[a.trade]}{s.assignments.length > 1 ? `, ${fmt(a.sharePercent)}% share` : ""}</span></div></div>
        ))}
        {s.section === "Painting" && wo.paint.lines.length ? (
          <div className="boxed" style={{ padding: "10px 12px", marginBottom: 6 }}>
            <div className="row" style={{ justifyContent: "space-between" }}>
              <span><b>{fmtPanels(wo.paint.panels)} {wo.paint.panels === 1 ? "panel" : "panels"}</b>{money && wo.paint.amount != null ? <span className="muted"> at {fmt(wo.paint.rate)}</span> : null}</span>
              <button className="btn sm" onClick={onPaint}>{can(me, "JobAmountsSet") || can(me, "CostSheetEnter") ? "Count panels" : "Panels"}</button>
            </div>
            {many ? <div className="wocount">{wo.paint.bills.map((b) => <span key={b.bill} className="row" style={{ gap: 5 }}><BillTag name={b.bill} /><span className="muted">{fmtPanels(b.panels)}</span></span>)}</div> : null}
          </div>
        ) : null}
        {s.drItems.length ? <div className="note a" style={{ marginTop: 10 }}><Info size={16} /><div><b>DR, take off and show the assessor:</b> {s.drItems.join(", ")}</div></div> : null}
        <TaskList s={s} jobId={wo.jobId} many={many} />
        {s.notes ? <div className="note b" style={{ marginTop: 10 }}><Info size={16} />{s.notes}</div> : null}
      </div>
      {facts.length ? <dl className="wofoot">{facts.map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}</dl> : null}
    </div>
  );
}

/** The tick list. Anyone on the section, or the workshop manager, can tick items. */
export function TaskList({ s, jobId, big, many }: { s: { id: number; tasks: WorkTask[]; status: SectionStatus }; jobId: number; big?: boolean; many?: boolean }) {
  const qc = useQueryClient();
  const me = useMe();
  const allowed = can(me, "WorkOrdersEdit") || me.role === "Technician";
  const tick = useMutation({
    mutationFn: (t: WorkTask) => api.post(`/api/work-sections/${s.id}/tasks`, { key: t.key, done: !t.done }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["work-order", String(jobId)] });
      qc.invalidateQueries({ queryKey: ["my-jobs"] });
      qc.invalidateQueries({ queryKey: ["job", String(jobId)] });
      qc.invalidateQueries({ queryKey: ["activity"] });
      qc.invalidateQueries({ queryKey: ["home"] });
    },
    onError: (e) => toast("r", (e as Error).message),
  });
  if (s.tasks.length === 0) return <div className="muted" style={{ marginTop: 6 }}>Nothing on the estimate for this section yet.</div>;
  const locked = !allowed || ((s.status === "Done" || s.status === "QcPassed") && !can(me, "WorkOrdersEdit"));
  return (
    <ul className={`ticks ${big ? "big" : ""}`}>
      {s.tasks.map((t) => (
        <li key={t.key} className={`${t.report ? "dr" : ""} ${t.waiting && !t.report ? "wait" : ""}`}>
          <button className="tick" disabled={locked || tick.isPending} aria-pressed={t.done} onClick={() => tick.mutate(t)}
            title={t.lineNo ? `Line ${t.lineNo}${t.estimate && t.estimate !== "Main" ? ` on ${t.estimate}` : ""}` : undefined}>
            <span className={`cb ${t.done ? "on" : ""}`}>{t.done ? <Check size={13} strokeWidth={3} /> : null}</span>
            <span className="tt">{t.text}</span>
            <span className="tags">
              {t.waiting && !t.report ? <span className="wt">waiting</span> : null}
              {t.report ? <span className="cd c-a" title={t.report === "DR" ? "Dismantle and report" : "Test run report"}>{t.report}</span> : null}
              {many && t.bill ? <BillTag name={t.bill} /> : null}
            </span>
          </button>
        </li>
      ))}
    </ul>
  );
}

/**
 * The painting sheet: each paint line counts one panel, a touch-up half, unless the workshop manager counts it otherwise.
 * The painter is paid the panels on each bill at the rate per panel.
 */
function PaintSheetModal({ wo, onClose }: { wo: WorkOrder; onClose: () => void }) {
  const me = useMe();
  const qc = useQueryClient();
  const editable = can(me, "JobAmountsSet") || can(me, "CostSheetEnter");
  const money = seesPay(me);
  const p = wo.paint;
  const [counts, setCounts] = useState<Record<number, number>>(() => Object.fromEntries(p.lines.map((l) => [l.lineId, l.panels])));
  const [ownRate, setOwnRate] = useState(p.rateSet);
  const [rate, setRate] = useState(p.rateSet && p.rate != null ? String(p.rate) : "");
  const [err, setErr] = useState<string | null>(null);
  const usedRate = ownRate ? Number(rate) || 0 : p.garageRate ?? p.rate ?? 0;
  const bills = wo.bills.filter((b) => p.lines.some((l) => l.bill === b));
  const panelsOf = (b: string) => p.lines.filter((l) => l.bill === b).reduce((a, l) => a + (counts[l.lineId] ?? 0), 0);
  const total = p.lines.reduce((a, l) => a + (counts[l.lineId] ?? 0), 0);
  const save = useMutation({
    mutationFn: () => api.put<WorkOrder>(`/api/jobs/${wo.jobId}/paint-panels`, {
      jobVersion: wo.jobVersion, rate: ownRate ? Number(rate) : null, counts: p.lines.map((l) => ({ lineId: l.lineId, panels: counts[l.lineId] ?? 0 })),
    }),
    onSuccess: (d) => {
      qc.setQueryData(["work-order", String(wo.jobId)], d);
      qc.invalidateQueries({ queryKey: ["job", String(wo.jobId)] });
      qc.invalidateQueries({ queryKey: ["costing", String(wo.jobId)] });
      toast("g", "Panels saved.");
      onClose();
    },
    onError: (e) => setErr((e as ApiError).message),
  });
  const step = (id: number, d: number) => setCounts({ ...counts, [id]: Math.min(10, Math.max(0, (counts[id] ?? 0) + d)) });

  return (
    <Modal title="Painting: panels for the painter" onClose={onClose} width={760}>
      <div style={{ display: "grid", gap: 14 }}>
        <p className="muted" style={{ margin: 0 }}>Every paint line counts as one panel and a touch-up as half. Change a count when a line took more or less work, for example a bumper with a large repair at one and a half.</p>
        <div className="tw"><table className="t">
          <thead><tr><th style={{ width: 70 }}>No</th><th>Paint line</th>{bills.length > 1 ? <th>Bill</th> : null}<th>Marked</th><th className="r" style={{ width: 150 }}>Panels</th></tr></thead>
          <tbody>{p.lines.map((l) => {
            const n = counts[l.lineId] ?? 0;
            const changed = n !== (l.work === "TouchUp" ? 0.5 : 1);
            return (
              <tr key={l.lineId}>
                <td className="muted" style={{ whiteSpace: "nowrap" }}>{l.estimate !== "Main" ? `${l.estimate}, ` : ""}{l.lineNo}</td>
                <td><b>{l.description}</b></td>
                {bills.length > 1 ? <td><BillTag name={l.bill} /></td> : null}
                <td className="muted">{l.work ? PANEL_WORK[l.work].name : "Paint"}</td>
                <td className={`r ${changed ? "changed" : ""}`}>{editable ? (
                  <span className="stepper" aria-label={`Panels for ${l.description}`}>
                    <button type="button" aria-label="A quarter panel less" disabled={n <= 0} onClick={() => step(l.lineId, -0.25)}>-</button>
                    <b>{fmtPanels(n)}</b>
                    <button type="button" aria-label="A quarter panel more" disabled={n >= 10} onClick={() => step(l.lineId, 0.25)}>+</button>
                  </span>) : <b>{fmtPanels(n)}</b>}</td>
              </tr>
            );
          })}</tbody>
          <tfoot>{bills.map((b) => (
            <tr key={b}><td /><td colSpan={bills.length > 1 ? 3 : 2}>{bills.length > 1 ? <BillTag name={b} /> : <b>Total</b>}{money ? <span className="muted"> {fmtPanels(panelsOf(b))} at {fmt(usedRate)}</span> : null}</td>
              <td className="r"><b>{money ? fmt(Math.round(panelsOf(b) * usedRate * 100) / 100) : fmtPanels(panelsOf(b))}</b></td></tr>
          ))}
          {bills.length > 1 ? <tr><td /><td colSpan={3}><b>All bills</b> <span className="muted">{fmtPanels(total)} panels</span></td><td className="r"><b>{money ? fmt(Math.round(total * usedRate * 100) / 100) : fmtPanels(total)}</b></td></tr> : null}
          </tfoot>
        </table></div>
        {money ? (
          <div className="row" style={{ flexWrap: "wrap", gap: 12 }}>
            <label className="row" style={{ gap: 8 }}><input type="checkbox" checked={!ownRate} disabled={!editable} onChange={(e) => setOwnRate(!e.target.checked)} />
              Garage rate, {fmt(p.garageRate)} a panel</label>
            {ownRate ? <label className="row" style={{ gap: 8 }}>Rate on this job
              <input className="cell-in num" style={{ width: 110 }} inputMode="decimal" value={rate} disabled={!editable} autoFocus
                onChange={(e) => setRate(e.target.value.replace(/[^0-9.]/g, ""))} aria-label="Rate per panel on this job" /></label> : null}
            <span className="muted" style={{ flex: 1, minWidth: 200 }}>The garage rate is changed under Settings.</span>
          </div>
        ) : null}
        {err ? <div className="note r">{err}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>{editable ? "Cancel" : "Close"}</button>
          {editable ? <button className="btn pri" disabled={save.isPending || (ownRate && !(Number(rate) >= 0 && rate !== ""))} onClick={() => save.mutate()}>Save panels</button> : null}</div>
      </div>
    </Modal>
  );
}

function SectionEditor({ s, wo, staff, onClose }: { s: WorkSectionView; wo: WorkOrder; staff: Employee[]; onClose: () => void }) {
  const qc = useQueryClient();
  const [status, setStatus] = useState<SectionStatus>(s.status);
  const [notes, setNotes] = useState(s.notes);
  const [jig, setJig] = useState<boolean | null>(s.jigMounting);
  // Who works on the section, and each one's share when two or more split the section's pay.
  const [people, setPeople] = useState(s.assignments.map((a) => ({ employeeId: a.employeeId, share: String(a.sharePercent) })));
  const shareTotal = people.reduce((a, p) => a + (Number(p.share) || 0), 0);
  const sharesOk = people.length <= 1 || Math.abs(shareTotal - 100) < 0.005;
  const [err, setErr] = useState<string | null>(null);
  useEffect(() => setErr(null), [s.version]);

  const evenly = (list: { employeeId: number; share: string }[]) => {
    const each = Math.floor(10000 / Math.max(list.length, 1)) / 100;
    return list.map((p, i) => ({ ...p, share: String(i === list.length - 1 ? Math.round((100 - each * (list.length - 1)) * 100) / 100 : each) }));
  };
  const save = useMutation({
    mutationFn: () => api.put<WorkOrder>(`/api/work-sections/${s.id}`, {
      version: s.version, status, notes, jobAmount: null,
      assignments: people.map((p) => ({ employeeId: p.employeeId, sharePercent: people.length === 1 ? 100 : Number(p.share) || 0, amount: null })),
      jigMounting: s.section === "Denting" ? jig : null, boothLineUp: null,
    }),
    onSuccess: (d) => {
      qc.setQueryData(["work-order", String(wo.jobId)], d);
      qc.invalidateQueries({ queryKey: ["job", String(wo.jobId)] });
      qc.invalidateQueries({ queryKey: ["home"] });
      toast("g", `${WORK_SECTION[s.section]} saved.`);
      onClose();
    },
    onError: (e) => setErr((e as ApiError).message),
  });

  const active = staff.filter((e) => e.isActive && !people.some((p) => p.employeeId === e.id));

  return (
    <Modal title={`${WORK_SECTION[s.section]} ${s.subNo}`} onClose={onClose} width={580}>
      <div style={{ display: "grid", gap: 14 }}>
        <div className="seg" style={{ display: "flex" }}>
          {(["NotStarted", "InProgress", "Done"] as SectionStatus[]).map((x) => <button key={x} className={status === x ? "on" : ""} style={{ flex: 1 }} onClick={() => setStatus(x)}>{SECTION_STATUS[x][0]}</button>)}
        </div>
        <div>
          <div className="row" style={{ justifyContent: "space-between", marginBottom: 8 }}><b>Who works on it</b>
            {people.length > 1 ? <span className={sharesOk ? "muted" : ""} style={sharesOk ? undefined : { color: "var(--red)" }}>Shares add up to <b>{fmt(shareTotal)}%</b></span> : null}</div>
          {people.length === 0 ? <div className="muted" style={{ marginBottom: 8 }}>Nobody on this section yet.</div> : null}
          {people.map((p, i) => {
            const e = staff.find((x) => x.id === p.employeeId) ?? s.assignments.find((x) => x.employeeId === p.employeeId);
            return (
              <div key={p.employeeId} className="row" style={{ marginBottom: 8 }}>
                {e ? <Avatar name={e.name} size={30} /> : null}
                <span style={{ flex: 1 }}><b>{e?.name}</b> <span className="muted">{e ? TRADE[e.trade] : ""}</span></span>
                {people.length > 1 ? <span className="row" style={{ gap: 4 }}><input className="cell-in num" style={{ width: 70 }} value={p.share} inputMode="decimal" aria-label={`Share for ${e?.name ?? "this person"}`}
                  onChange={(ev) => setPeople(people.map((x, k) => (k === i ? { ...x, share: ev.target.value.replace(/[^0-9.]/g, "") } : x)))} />%</span> : null}
                <button className="btn sm" aria-label="Remove person" onClick={() => setPeople(evenly(people.filter((_, k) => k !== i)))}><Trash2 size={14} /></button>
              </div>
            );
          })}
          <select className="inp" value="" onChange={(e) => {
            if (!e.target.value) return;
            setPeople(evenly([...people, { employeeId: Number(e.target.value), share: "0" }]));
          }}>
            <option value="">{staff.length ? "Add a person" : "Add staff under Staff and payroll first"}</option>
            {active.map((e) => <option key={e.id} value={e.id}>{e.name}, {TRADE[e.trade]}</option>)}
          </select>
          <div className="muted sm" style={{ marginTop: 8 }}>
            {s.section === "Painting" ? "The painter is paid by the panels. When two share the painting, their shares split it." : "Write each person's labour on your paper. The accountant types it into the costing sheet, bill by bill."}
          </div>
        </div>
        {s.section === "Denting" ? (
          <div className="row"><b style={{ flex: 1 }}>Jig mounting</b>
            <div className="seg">{([[true, "Yes"], [false, "No"]] as const).map(([v, l]) => <button key={l} className={jig === v ? "on" : ""} onClick={() => setJig(v)}>{l}</button>)}</div></div>
        ) : null}
        <textarea className="inp" rows={2} placeholder="Comments for the team" value={notes} onChange={(e) => setNotes(e.target.value)} />
        {err ? <div className="note r">{err}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={save.isPending || !sharesOk} onClick={() => save.mutate()}>Save {WORK_SECTION[s.section].toLowerCase()}</button></div>
      </div>
    </Modal>
  );
}
