import { Fragment, useEffect, useState, type ReactNode } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { Route, Routes, useNavigate, useParams, useSearchParams } from "react-router-dom";
import { ArrowLeft, Printer } from "lucide-react";
import { api } from "../api";
import type { CostSheetView, Estimate, Insurer, Inventory, Job, JobPurchasing, Line, Me, OrderView, PanelWork, Profile, SalvageReportPrint, SheetLine, WorkOrder, WorkSection, WorkSectionView } from "../types";
import { BODY, CODE, PANEL_WORK, SECTIONS, SECTION_NAME, WORK_SECTION, billClass, fmt2, fmtDate, fmtPanels, todayIso, jobClaims } from "../ui";
import { CarDiagram } from "./Panels";
import { useLetterhead } from "../letterhead";
import { LETTERS, useInsuredParts, useLetterClaim, type LetterKind } from "./Letters";

const CSS = `
@page { size: A4; margin: 12mm; }
.pr { background: #E6E9E3; min-height: 100vh; padding: 24px 0; font-size: 12.5px; color: #1B2026; }
.pr .prbar { width: 186mm; margin: 0 auto 12px; display: flex; gap: 8px; }
.pr .sheet { width: 186mm; min-height: 270mm; margin: 0 auto; background: #fff; padding: 12mm; box-shadow: 0 4px 20px rgba(0,0,0,.12); }
.pr .head { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #1B2026; padding-bottom: 8px; margin-bottom: 10px; }
.pr .head img { max-height: 60px; max-width: 70mm; }
.pr .head .garage { font-size: 11.5px; color: #444; line-height: 1.45; }
.pr .head .title { text-align: right; } .pr .head .title b { font-size: 20px; letter-spacing: 1px; display: block; }
.pr .meta { display: grid; grid-template-columns: 1fr 1fr; gap: 6px 20px; margin-bottom: 10px; }
.pr .meta div { display: flex; gap: 8px; } .pr .meta span { color: #666; width: 92px; flex: none; }
.pr table { width: 100%; border-collapse: collapse; }
.pr th { text-align: left; font-size: 11px; color: #444; border-bottom: 1.5px solid #1B2026; padding: 5px 6px; }
.pr td { border-bottom: 1px solid #DDD; padding: 5px 6px; vertical-align: top; }
.pr td.r, .pr th.r { text-align: right; } .pr td.nw { white-space: nowrap; font-size: 11.5px; } .pr tr.sec td { font-weight: 700; background: #F1F3EF; }
.pr tr.sub td { font-weight: 700; } .pr td.blank { border-left: 1px solid #CCC; }
.pr .total { margin-left: auto; width: 70mm; margin-top: 8px; } .pr .total div { display: flex; justify-content: space-between; padding: 4px 6px; }
.pr .total .g { border-top: 2px solid #1B2026; font-weight: 700; font-size: 14px; }
.pr .boxes { display: grid; grid-template-columns: repeat(3, 1fr); gap: 12px; margin-top: 18px; }
.pr .boxes div { border: 1px solid #999; height: 26mm; padding: 6px; font-size: 11px; color: #555; }
.pr .notes { border: 1px solid #999; min-height: 22mm; padding: 6px; margin-top: 12px; font-size: 11px; color: #555; }
.pr .lh-top img { display: block; width: 100%; margin-bottom: 6px; }
.pr .lh-title { display: flex; justify-content: space-between; align-items: baseline; border-bottom: 2px solid #1B2026; padding-bottom: 6px; margin-bottom: 10px; }
.pr .lh-title b { font-size: 19px; letter-spacing: 1px; } .pr .lh-title span { text-align: right; color: #444; font-size: 11.5px; }
.pr .lh-bottom img { display: block; width: 100%; } .pr .lh-bottom { margin-top: 14px; }
.pr .lh-bottom-gap { height: 0; }
@media print { .pr .lh-bottom { position: fixed; left: 0; right: 0; bottom: 0; margin: 0; } .pr .lh-bottom-gap { height: 24mm; } .pr .sheet.has-lh .foot { display: none; } }
.pr .foot { margin-top: 14px; font-size: 10.5px; color: #777; display: flex; justify-content: space-between; }
@media print { .pr { background: #fff; padding: 0; } .pr .prbar { display: none; } .pr .sheet { box-shadow: none; padding: 0; width: auto; min-height: 0; } }
`;

export function PrintRoutes() {
  return (
    <Routes>
      <Route path="estimate/:id" element={<EstimatePrint kind="estimate" />} />
      <Route path="assessor/:id" element={<EstimatePrint kind="assessor" />} />
      <Route path="amended/:id" element={<AmendedPrint />} />
      <Route path="work-order/:id" element={<WorkOrderPrint />} />
      <Route path="inventory/:id" element={<InventoryPrint />} />
      <Route path="inventory-sheet/:id" element={<InventorySheetPrint />} />
      <Route path="costing/:id" element={<CostingPrint />} />
      <Route path="salvage-report/:id" element={<SalvagePrint />} />
      <Route path="letter/:id" element={<LetterPrint />} />
      <Route path="parts-quotation/:id" element={<PartsQuotationPrint />} />
      <Route path="purchase-order/:id" element={<PurchaseOrderPrint />} />
    </Routes>
  );
}

function Frame({ title, number, back, children, bare }: { title: string; number: string; back: string; children: ReactNode; bare?: boolean }) {
  const nav = useNavigate();
  const me = useQuery({ queryKey: ["me"], queryFn: () => api.get<Me>("/api/me"), retry: false });
  const profile = useQuery({ queryKey: ["profile"], queryFn: () => api.get<Profile>("/api/settings/profile"), enabled: !!me.data });
  const [logo, setLogo] = useState(true);
  const lh = useLetterhead();
  if (me.isLoading) return <div className="loading">Loading...</div>;
  if (!me.data) return <div className="empty">Please sign in first, then open the printout again.</div>;
  const p = profile.data;
  return (
    <div className="pr">
      <style>{CSS}</style>
      <div className="prbar">
        <button className="btn" onClick={() => ((window.history.state?.idx ?? 0) > 0 ? nav(-1) : nav(back))}><ArrowLeft size={16} />Back</button>
        <button className="btn pri" onClick={() => window.print()}><Printer size={16} />Print or save as PDF</button>
      </div>
      <div className={`sheet${lh.has && !bare ? " has-lh" : ""}`}>
        {bare ? null : lh.Top}
        {bare || !lh.has ? null : <div className="lh-title"><b>{title}</b><span>{number}<br />Printed {fmtDate(todayIso())}</span></div>}
        {bare || !lh.none ? null : <div className="head">
          <div>
            {logo ? <img src="/api/garage/logo" alt="" onError={() => setLogo(false)} /> : <b style={{ fontSize: 18 }}>{p?.name}</b>}
            <div className="garage">{logo ? <b>{p?.name}<br /></b> : null}{p?.address}{p?.phones ? <><br />{p.phones}</> : null}{p?.email ? <><br />{p.email}</> : null}
              {p?.registrationNo ? <><br />Reg. No. {p.registrationNo}</> : null}</div>
          </div>
          <div className="title"><b>{title}</b>{number}<br />Printed {fmtDate(todayIso())}</div>
        </div>}
        {children}
        {bare ? null : lh.Bottom}
        <div className="foot"><span>{p?.name}</span><span>Workshop Desk by Velkora Systems</span></div>
      </div>
    </div>
  );
}

/** The claim an estimate belongs to, when it is a further claim or a supplementary to one. Null for the job's own claim. */
function useOtherClaim(j: Job | undefined, e: { id: number; isClaim: boolean; claimEstimateId: number | null } | undefined) {
  const insurers = useQuery({ queryKey: ["insurers"], queryFn: () => api.get<Insurer[]>("/api/insurers") });
  if (!j || !e) return null;
  const head = e.isClaim ? j.estimates.find((x) => x.id === e.id) : e.claimEstimateId ? j.estimates.find((x) => x.id === e.claimEstimateId) : null;
  if (!head) return null;
  return { insurer: insurers.data?.find((i) => i.id === head.insurerId)?.name ?? "", claimNo: head.claimNo, accidentDate: head.accidentDate, label: head.label };
}

function JobMeta({ j, e }: { j: Job; e?: { id: number; isClaim: boolean; claimEstimateId: number | null } }) {
  const other = useOtherClaim(j, e);
  if (other) return (
    <div className="meta">
      <div><span>Vehicle</span><b>{j.vehicle.province} {j.vehicle.plateNo}</b></div>
      <div><span>Job</span><b>{j.jobNo}</b></div>
      <div><span>Make</span>{j.vehicle.make} ({BODY[j.bodyType]})</div>
      <div><span>Customer</span>{j.customer.name}</div>
      <div><span>Mobile</span>{j.customer.phone || "-"}</div>
      <div><span>Insurer</span>{other.insurer}</div>
      <div><span>Claim no.</span>{other.claimNo}</div>
      {other.accidentDate ? <div><span>Accident date</span>{fmtDate(other.accidentDate)}</div> : null}
      <div><span>Vehicle in</span>{fmtDate(j.vehicleInAt)}{j.mileageIn != null ? `, ${j.mileageIn} km` : ""}</div>
    </div>
  );
  return (
    <div className="meta">
      <div><span>Vehicle</span><b>{j.vehicle.province} {j.vehicle.plateNo}</b></div>
      <div><span>Job</span><b>{j.jobNo}</b></div>
      <div><span>Make</span>{j.vehicle.make} ({BODY[j.bodyType]})</div>
      <div><span>Customer</span>{j.customer.name}</div>
      <div><span>Mobile</span>{j.customer.phone || "-"}</div>
      {j.insurer ? <div><span>Insurer</span>{j.insurer.name}</div> : null}
      {j.claimNo ? <div><span>Claim no.</span>{j.claimNo}</div> : null}
      {j.accidentDate ? <div><span>Accident date</span>{fmtDate(j.accidentDate)}</div> : null}
      <div><span>Vehicle in</span>{fmtDate(j.vehicleInAt)}{j.mileageIn != null ? `, ${j.mileageIn} km` : ""}</div>
    </div>
  );
}

function bySection(lines: Line[]) {
  return SECTIONS.map((s) => ({ section: s, lines: lines.filter((l) => l.section === s) })).filter((g) => g.lines.length > 0);
}

function EstimatePrint({ kind }: { kind: "estimate" | "assessor" }) {
  const { id } = useParams();
  const est = useQuery({ queryKey: ["estimate", id], queryFn: () => api.get<Estimate>(`/api/estimates/${id}`) });
  const job = useQuery({ queryKey: ["job", String(est.data?.jobId)], queryFn: () => api.get<Job>(`/api/jobs/${est.data!.jobId}`), enabled: !!est.data });
  const e = est.data;
  const j = job.data;
  const label = !e || e.label === "Main" ? "" : ` (${e.paidByCustomer ? "customer's own work" : e.isClaim ? "claim" : "supplementary"} ${e.label})`;
  return (
    <Frame title={kind === "estimate" ? "ESTIMATE" : "ASSESSOR SHEET"} number={`${e?.estimateNo ?? ""}${label}`} back={`/estimates/${id}`}>
      {!e || !j ? <div className="loading">Loading...</div> : (
        <>
          <JobMeta j={j} e={e} />
          <table>
            <thead><tr><th style={{ width: 40 }}>No.</th><th>Description</th><th style={{ width: 40 }}>Code</th><th className="r" style={{ width: 90 }}>Estimate</th>
              {kind === "assessor" ? <><th className="r" style={{ width: 90 }}>Allowed</th><th style={{ width: 120 }}>Remarks</th></> : null}</tr></thead>
            <tbody>
              {bySection(e.lines).map((g) => (
                <Fragment key={g.section}>
                  <tr className="sec"><td colSpan={kind === "assessor" ? 6 : 4}>{SECTION_NAME[g.section]}</td></tr>
                  {g.lines.map((l) => (
                    <tr key={l.id}><td>{l.lineNo}</td><td>{l.description}</td><td>{l.basis !== "None" ? l.basis : ""}</td><td className="r">{fmt2(l.amount)}</td>
                      {kind === "assessor" ? <><td className="blank" /><td className="blank" /></> : null}</tr>
                  ))}
                  <tr className="sub"><td /><td>{SECTION_NAME[g.section]} total</td><td /><td className="r">{fmt2(g.lines.reduce((a, l) => a + l.amount, 0))}</td>
                    {kind === "assessor" ? <><td className="blank" /><td className="blank" /></> : null}</tr>
                </Fragment>
              ))}
            </tbody>
          </table>
          <div className="total"><div className="g"><span>Estimate total</span><span>{fmt2(e.summary.estimateTotal)}</span></div></div>
          {kind === "assessor" ? (
            <>
              <div className="notes">Special notes</div>
              <div className="boxes"><div>Assessor name and date</div><div>Signature</div><div>Seal</div></div>
            </>
          ) : <div className="notes">Prices are estimates and subject to the insurer's assessment. Parts marked RC are reconditioned, AP agent price, MR market price, SH second hand.</div>}
        </>
      )}
    </Frame>
  );
}

/** The estimate as the assessor amended it: his decision and the allowed amount on every line, from the latest saved revision. */
function AmendedPrint() {
  const { id } = useParams();
  const est = useQuery({ queryKey: ["estimate", id], queryFn: () => api.get<Estimate>(`/api/estimates/${id}`) });
  const job = useQuery({ queryKey: ["job", String(est.data?.jobId)], queryFn: () => api.get<Job>(`/api/jobs/${est.data!.jobId}`), enabled: !!est.data });
  const e = est.data;
  const j = job.data;
  const rev = e?.revisions.filter((r) => r.isLocked).sort((a, b) => b.revisionNo - a.revisionNo)[0];
  const label = !e || e.label === "Main" ? "" : ` (${e.paidByCustomer ? "customer's own work" : e.isClaim ? "claim" : "supplementary"} ${e.label})`;
  const out = e?.summary.lines ?? [];
  const sections = SECTIONS.filter((sec) => out.some((l) => l.effectiveSection === sec));
  const groups = e?.summary.groups ?? [];
  return (
    <Frame title="AMENDED ESTIMATE" number={`${e?.estimateNo ?? ""}${label}`} back={`/estimates/${id}`}>
      {!e || !j ? <div className="loading">Loading...</div> : !rev ? <div className="empty">The assessor's revision has not been saved yet.</div> : (
        <>
          <JobMeta j={j} e={e} />
          <div className="meta" style={{ marginTop: -4 }}>
            <div><span>Revision</span>{rev.revisionNo}</div><div><span>Assessor</span>{rev.assessorName}</div>
            <div><span>Visit date</span>{fmtDate(rev.visitDate)}</div><div><span>Lines still open</span>{e.summary.pendingLines || "None"}</div>
          </div>
          <table>
            <thead><tr><th style={{ width: 36 }}>No.</th><th>Description</th><th className="r" style={{ width: 86 }}>Estimate</th><th style={{ width: 70 }}>Assessor</th>
              <th className="r" style={{ width: 86 }}>Allowed</th><th className="r" style={{ width: 86 }}>Customer</th></tr></thead>
            <tbody>
              {sections.map((sec) => {
                const rows = out.filter((l) => l.effectiveSection === sec);
                const gs = groups.filter((g) => g.section === sec);
                return (
                  <Fragment key={sec}>
                    <tr className="sec"><td colSpan={6}>{SECTION_NAME[sec]}</td></tr>
                    {rows.map((l) => (
                      <tr key={l.lineId}><td>{l.lineNo}</td><td>{l.description}{l.group ? ` (group ${l.group})` : ""}{l.section !== l.effectiveSection ? `, moved from ${SECTION_NAME[l.section].toLowerCase()}` : ""}</td>
                        <td className="r">{fmt2(l.estimateAmount)}</td>
                        <td>{l.state === "NotAssessed" ? "Not assessed" : l.code ? CODE[l.code].short : ""}</td>
                        <td className="r">{l.state === "Pending" ? "Waiting" : l.group ? "" : l.insurer ? fmt2(l.insurer) : l.state === "NotAllowed" ? "Nil" : ""}</td>
                        <td className="r">{l.customer ? fmt2(l.customer) : ""}</td></tr>
                    ))}
                    {gs.map((g) => <tr key={g.label}><td /><td>Group {g.label}, lines {g.lineNos.join(", ")}</td><td /><td>G</td><td className="r">{fmt2(g.amount)}</td><td /></tr>)}
                    <tr className="sub"><td /><td>{SECTION_NAME[sec]} total</td><td className="r">{fmt2(rows.reduce((a, l) => a + l.estimateAmount, 0))}</td><td />
                      <td className="r">{fmt2(e.summary.insurerBySection[sec] ?? 0)}</td><td className="r">{fmt2(rows.reduce((a, l) => a + l.customer, 0))}</td></tr>
                  </Fragment>
                );
              })}
            </tbody>
          </table>
          <div className="total">
            <div><span>Estimate total</span><span>{fmt2(e.summary.estimateTotal)}</span></div>
            <div><span>Customer pays</span><span>{fmt2(e.summary.customerTotal)}</span></div>
            <div className="g"><span>Allowed by the insurer</span><span>{fmt2(e.summary.insurerTotal)}</span></div>
          </div>
          {rev.notes ? <div className="notes">Assessor's notes: {rev.notes}</div> : null}
        </>
      )}
    </Frame>
  );
}

const WO_CSS = `
.pr .wo .wopage { break-after: page; page-break-after: always; }
.pr .wo .wopage:last-child { break-after: auto; page-break-after: auto; }
.pr .wo .wopage + .wopage { margin-top: 14mm; padding-top: 10mm; border-top: 1px dashed #bbb; }
@media print { .pr .wo .wopage + .wopage { margin-top: 0; padding-top: 0; border-top: none; } }
.pr .wo .wobar { display: flex; justify-content: space-between; background: #1B2026; color: #fff; font-weight: 800; font-size: 16px; letter-spacing: .6px; padding: 4px 10px; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
.pr .wo .wobar span { font-size: 14px; letter-spacing: .4px; }
.pr .wo .noappr { border: 2px solid #B42318; color: #B42318; font-weight: 700; padding: 4px 8px; margin: 4px 0 2px; font-size: 11px; }
.pr .wo .meta4 { display: grid; grid-template-columns: 1fr 1fr 1.3fr; gap: 2mm 6mm; padding: 3mm 1mm 2mm; font-size: 11.5px; }
.pr .wo .meta4 b { display: block; font-size: 8.6px; color: #666; letter-spacing: .3px; }
.pr .wo .bills { display: flex; flex-wrap: wrap; gap: 2mm 6mm; font-size: 10.8px; padding: 1.5mm 1mm 1mm; border-top: 1px solid #ddd; }
.pr .wo .bills.sm { border: none; justify-content: flex-end; padding-top: 1.5mm; }
.pr .wo .bills span { display: inline-flex; align-items: center; gap: 5px; }
.pr .wo .bt { font-style: normal; display: inline-block; padding: 0 5px; border-radius: 3px; font-size: 9.6px; font-weight: 800; border: 1px solid currentColor; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
.pr .wo .bt.b0 { color: #2C5C96; background: #E6EEF8; } .pr .wo .bt.b1 { color: #5E3E86; background: #F0E9F7; } .pr .wo .bt.b2 { color: #1F6A62; background: #E2F2F0; } .pr .wo .bt.bc { color: #7A5208; background: #FCF1DC; }
.pr .wo .sheetno { font-size: 9.4px; color: #777; text-align: right; margin: 1mm 0 1.5mm; }
.pr .wo table { width: 100%; border-collapse: collapse; border: 1px solid #555; }
.pr .wo th, .pr .wo td { border: 1px solid #999; padding: 1.8px 5px; font-size: 10.6px; }
.pr .wo th { text-align: center; color: #1B2026; background: #F1F3EF; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
.pr .wo td.no, .pr .wo td.c { text-align: center; } .pr .wo td.qc { text-align: center; font-weight: 800; }
.pr .wo td.drc { text-align: center; font-weight: 800; color: #B45309; }
.pr .wo tr.g td { font-weight: 700; background: #F6F7F4; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
.pr .wo tr.drrow td { background: #FFF1D6; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
.pr .wo tr.waitrow td { color: #555; }
.pr .wo tr.tot td { font-weight: 700; background: #F6F7F4; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
.pr .wo .est { color: #777; font-size: 9.4px; } .pr .wo .wt { font-size: 8.8px; font-weight: 800; color: #B42318; letter-spacing: .3px; }
.pr .wo .facts2 { margin-top: 4mm; }
.pr .wo .diag { border: 1px solid #ccc; border-radius: 2mm; padding: 2mm 3mm 1.5mm; margin-top: 3mm; }
.pr .wo .legend { display: flex; flex-wrap: wrap; gap: 1mm 5mm; justify-content: center; font-size: 9.8px; margin-top: 1mm; }
.pr .wo .legend i { display: inline-block; width: 9px; height: 9px; border-radius: 2px; margin-right: 3px; vertical-align: -1px; border: 1px solid #888; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
.pr .wo .facts2 ul { margin: 0; padding-left: 14px; font-size: 11px; line-height: 1.6; columns: 2; column-gap: 8mm; }
.pr .wo .yn b { text-decoration: underline; } .pr .wo .yn span { color: #999; }
.pr .wo table.labour { margin-top: 3mm; } .pr .wo table.labour td { height: 6.4mm; }
.pr .wo .com { border: 1.2px solid #1B2026; margin-top: 4mm; padding: 2mm 4mm; font-size: 11px; }
.pr .wo .com b { display: block; font-size: 12.5px; margin-bottom: 1mm; }
.pr .wo .com .ln { border-bottom: 1px dotted #777; height: 6mm; }
.pr .wo .sig3 { display: grid; grid-template-columns: 1fr 1fr 1fr; gap: 14mm; margin-top: 10mm; text-align: center; font-size: 11px; }
.pr .wo .diag, .pr .wo table.labour, .pr .wo .com, .pr .wo .sig3 { break-inside: avoid; page-break-inside: avoid; }
.pr .wo .sig3 div div { border-top: 1px dotted #333; padding-top: 2px; }
`;

const DENT_MARKS: PanelWork[] = ["Replace", "ReplacePaint", "DentPaint", "RemoveRefit"];
const PAINT_MARKS: PanelWork[] = ["ReplacePaint", "DentPaint", "Paint", "TouchUp"];

/**
 * The work order as the workshop uses it: one sheet for each team. Every line shows the bill it belongs to, so the work on
 * two claims and the customer's own work can be told apart on the floor. Lines still waiting for the assessor are marked.
 * The workshop manager writes the labour per bill in the box; the accountant types it into the costing sheet.
 */
function WorkOrderPrint() {
  const { id } = useParams();
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const wo = useQuery({ queryKey: ["work-order", id], queryFn: () => api.get<WorkOrder>(`/api/jobs/${id}/work-order`) });
  const insurers = useQuery({ queryKey: ["insurers"], queryFn: () => api.get<Insurer[]>("/api/insurers") });
  const j = job.data;
  const w = wo.data;
  if (!j || !w) return <Frame title="WORK ORDER" number="" back={`/jobs/${id}?tab=work`} bare><div className="loading">Loading...</div></Frame>;

  const claims = jobClaims(j, insurers.data);
  const billLabel = (b: string) => {
    if (b === "Customer") return "Customer's own work";
    const c = claims[(Number(b.replace(/^Claim\s*/, "")) || 1) - 1];
    return c ? `${c.insurer}${c.claimNo ? `, ${c.claimNo}` : ""}` : b;
  };
  const many = w.bills.length > 1;
  const sec = (s: WorkSection) => w.sections.find((x) => x.section === s);
  const people = (x?: { assignments: { name: string }[] }) => x?.assignments.map((a) => a.name).join(", ") ?? "";
  const marks = (keep: PanelWork[]) => Object.fromEntries(j.panels.filter((p) => keep.includes(p.work)).map((p) => [p.panelId, p.work]));
  const panelsOf = new Map(w.paint.lines.map((l) => [`L${l.lineId}`, l.panels]));
  type Team = { key: string; title: string; sections: WorkSection[]; diagram?: PanelWork[] };
  // Parts and miscellaneous work go with the denting team on body work. A mechanical job (mechanical work only) has
  // them on the mechanical repair sheet, so it never prints a denting sheet it does not need.
  const mechanicalJob = j.categories.length > 0 ? j.categories.length === 1 && j.categories[0] === "Mechanical" : j.jobType === "Mechanical";
  const body = !mechanicalJob;
  const teams: Team[] = ([
    { key: "dent", title: "DENTING AND FITTING", sections: (body ? ["Denting", "SpareParts", "Misc"] : []) as WorkSection[], diagram: DENT_MARKS },
    { key: "paint", title: "PAINTING", sections: ["Painting"] as WorkSection[], diagram: PAINT_MARKS },
    { key: "mech", title: "MECHANICAL REPAIR", sections: (body ? ["Mechanical"] : ["Mechanical", "SpareParts", "Misc"]) as WorkSection[] },
  ]).filter((t) => t.sections.some((s) => sec(s)));
  const printed = fmtDate(todayIso());

  const header = (t: Team, i: number) => (
    <>
      <div className="wobar">WORK ORDER<span>{t.title}</span></div>
      {w.notApproved ? <div className="noappr">APPROVAL NOT GRANTED. Work started before the assessor's approval{w.workAllowedBy ? `, allowed by ${w.workAllowedBy} (${w.workAllowedHow.toLowerCase()})` : ""}. Lines marked WAITING are not approved yet.</div> : null}
      <div className="meta4">
        <span><b>JOB NO</b>{j.jobNo}</span><span><b>VEHICLE</b>{j.vehicle.province}-{j.vehicle.plateNo}</span><span><b>MAKE</b>{j.vehicle.make}</span>
        <span><b>CUSTOMER</b>{w.customer}</span><span><b>SERVICE ADVISOR</b>{w.advisor || "-"}</span><span><b>NEEDED BY</b>{w.promisedOn ? fmtDate(w.promisedOn) : "-"}</span>
      </div>
      {many ? <div className="bills">{w.bills.map((b) => <span key={b}><i className={`bt ${billClass(b)}`}>{b}</i>{billLabel(b)}</span>)}</div> : null}
      <div className="sheetno">Sheet {i + 1} of {teams.length}, printed {printed}</div>
    </>
  );

  return (
    <Frame title="WORK ORDER" number={j.jobNo} back={`/jobs/${id}?tab=work`} bare>
      <div className="wo">
        <style>{WO_CSS}</style>
        {teams.map((t, i) => {
          const secs = t.sections.map(sec).filter(Boolean) as WorkSectionView[];
          const painting = t.key === "paint";
          const dr = [...new Set(secs.flatMap((s) => s.drItems))];
          // The diagram takes the room the lines leave, so a sheet stays on one A4 page: large for short lists, smaller for long ones.
          const rows = secs.reduce((n, x) => n + Math.max(1, x.tasks.length), 0) + (secs.length > 1 ? secs.length : 0) + (painting ? 2 : 0);
          const diagramMm = Math.round(Math.max(36, Math.min(72, 92 - rows * 4)));
          let n = 0;
          return (
            <div key={t.key} className="wopage">
              {header(t, i)}
              <table className="lines">
                <thead><tr><th style={{ width: "8mm" }}>No.</th><th>Work</th>{many ? <th style={{ width: "17mm" }}>Bill</th> : null}
                  {painting ? <th style={{ width: "13mm" }}>Panels</th> : <th style={{ width: "10mm" }}>DR</th>}<th style={{ width: "11mm" }}>Done</th><th style={{ width: "11mm" }}>QC</th></tr></thead>
                <tbody>{secs.map((s) => (
                  <Fragment key={s.id}>
                    {secs.length > 1 ? <tr className="g"><td colSpan={many ? 6 : 5}>{WORK_SECTION[s.section]}{s.assignments.length ? `: ${people(s)}` : ""}</td></tr> : null}
                    {s.tasks.length === 0 ? <tr><td className="no" /><td style={{ color: "#888" }}>Nothing on the estimates yet</td>{many ? <td /> : null}<td /><td /><td /></tr> : s.tasks.map((x) => (
                      <tr key={x.key} className={x.report ? "drrow" : x.waiting ? "waitrow" : ""}>
                        <td className="no">{++n}</td>
                        <td>{x.text}{x.estimate && x.estimate !== "Main" && !x.report ? <span className="est"> {x.estimate}</span> : null}{x.waiting && !x.report ? <span className="wt"> WAITING</span> : null}</td>
                        {many ? <td className="c">{x.bill ? <i className={`bt ${billClass(x.bill)}`}>{x.bill}</i> : null}</td> : null}
                        {painting ? <td className="c"><b>{panelsOf.has(x.key) ? fmtPanels(panelsOf.get(x.key)!) : ""}</b></td> : <td className="drc">{x.report}</td>}
                        <td className="qc">{x.done ? "\u2713" : ""}</td><td className="qc" />
                      </tr>
                    ))}
                  </Fragment>
                ))}
                {painting ? <tr className="tot"><td /><td>Panels for the painter{many ? "" : ""}</td>{many ? <td /> : null}<td className="c"><b>{fmtPanels(w.paint.panels)}</b></td><td /><td /></tr> : null}
                </tbody>
              </table>
              {painting && many ? <div className="bills sm">{w.paint.bills.map((b) => <span key={b.bill}><i className={`bt ${billClass(b.bill)}`}>{b.bill}</i>{fmtPanels(b.panels)} {b.panels === 1 ? "panel" : "panels"}</span>)}</div> : null}
              <div className="facts2">
                <ul>
                  {t.key === "dent" ? <li><b>Jig mounting:</b> {yn(sec("Denting")?.jigMounting ?? null)}</li> : null}
                  {dr.length ? <li><b>DR, take off and show the assessor:</b> {dr.join(", ")}</li> : null}
                  {secs.map((s) => <li key={s.id}><b>{s.section === "Painting" ? "Painter" : s.section === "Denting" ? "Denter" : s.section === "SpareParts" ? "Fitter" : s.section === "Mechanical" ? "Mechanic" : WORK_SECTION[s.section]}:</b> {people(s) || "............................................"}</li>)}
                  {painting ? <li><b>Colour code:</b> ............................</li> : null}
                  {secs.filter((s) => s.notes).map((s) => <li key={`n${s.id}`}><b>Note:</b> {s.notes}</li>)}
                  {i === 0 && w.jobNotes ? <li><b>Customer says:</b> {w.jobNotes}</li> : null}
                </ul>
              </div>
              {t.diagram ? <div className="diag">
                <CarDiagram body={j.bodyType} marks={marks(t.diagram)} height={`${diagramMm}mm`} sideways />
                <div className="legend">{(Object.keys(PANEL_WORK) as PanelWork[]).filter((k) => t.diagram!.includes(k) && j.panels.some((p) => p.work === k)).map((k) => (
                  <span key={k}><i style={{ background: PANEL_WORK[k].fill }} />{PANEL_WORK[k].name}</span>))}</div>
              </div> : null}
              {painting ? null : (
                <table className="labour">
                  <thead><tr><th colSpan={4}>Labour, written by the workshop manager</th></tr><tr><th style={{ width: "26mm" }}>Bill</th><th>Work done</th><th style={{ width: "38mm" }}>Name</th><th style={{ width: "28mm" }}>Amount</th></tr></thead>
                  <tbody>{(many ? w.bills : [w.bills[0] ?? ""]).flatMap((b) => [0, 1].map((k) => (
                    <tr key={`${b}${k}`}><td>{k === 0 && many ? <i className={`bt ${billClass(b)}`}>{b}</i> : ""}</td><td /><td /><td /></tr>)))}</tbody>
                </table>
              )}
              <div className="com"><b>Comments</b><div className="ln" /></div>
              <div className="sig3">
                <div><div>{painting ? "Painter" : t.key === "mech" ? "Mechanic" : "Denter"}</div></div>
                <div><div>Service advisor</div></div>
                <div><div>Workshop manager</div></div>
              </div>
            </div>
          );
        })}
      </div>
    </Frame>
  );
}

const yn = (v: boolean | null) => <span className="yn">{v === true ? <><b>Yes</b> <span>|</span> No</> : v === false ? <>Yes <span>|</span> <b>No</b></> : <>Yes <span>|</span> No</>}</span>;

function InventoryPrint() {
  const { id } = useParams();
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const inv = useQuery({ queryKey: ["inventory", id], queryFn: () => api.get<Inventory | null>(`/api/jobs/${id}/inventory`) });
  const j = job.data;
  const v = inv.data;
  const state = { Present: "Present", Missing: "Missing", NotApplicable: "N/A" } as const;
  return (
    <Frame title="VEHICLE CHECK-IN" number={j?.jobNo ?? ""} back={`/jobs/${id}/inventory`}>
      {!j || inv.isLoading ? <div className="loading">Loading...</div> : !v ? <div>No check-in saved yet.</div> : (
        <>
          <JobMeta j={j} />
          <div className="meta"><div><span>Fuel level</span><b>{v.fuelLevel || "-"}</b></div><div><span>Mileage</span><b>{v.mileage ?? "-"} km</b></div></div>
          <table>
            <thead><tr><th>Item</th><th>State</th><th className="r">Qty</th><th>Note</th></tr></thead>
            <tbody>{v.lines.map((l) => <tr key={l.itemName}><td>{l.itemName}</td><td>{state[l.state]}</td><td className="r">{l.quantity ?? ""}</td><td>{l.note}</td></tr>)}</tbody>
          </table>
          <div className="notes" style={{ whiteSpace: "pre-wrap" }}>Remarks: {v.remarks}</div>
          <div className="boxes"><div>Customer signature</div><div>Received by</div><div>Date and time</div></div>
        </>
      )}
    </Frame>
  );
}

// Paper vehicle inventory sheet, laid out like the garage's own form. Staff print it,
// tick it by hand, get it signed and upload the scan back to the job.
type SheetItem = [name: string, sides?: "LR" | "LHRH"];
const SHEET_LEFT: SheetItem[] = [
  ["Front Lamp - Head", "LR"], ["Front Lamp - Dim", "LR"], ["Hazard"], ["Fog Lamp", "LHRH"], ["Front Signal Lamp", "LHRH"],
  ["Water Nipple"], ["H/L Washer Nipple"], ["Fender Signal Lamp", "LHRH"], ["Winker Lamp", "LHRH"],
  ["Side Mirror (U/D/L/R/Rotate)", "LHRH"], ["Side Mirror (Dual Power)", "LHRH"], ["Brake Lamp", "LHRH"],
  ["Parking Lamp - Front", "LHRH"], ["Parking Lamp - Rear", "LHRH"], ["Reverse Lamp", "LHRH"], ["Center Brake Lamp"],
  ["Rear Signal Lamp", "LHRH"], ["Four Rim Cups"], ["Wiper Arm"], ["Tow Cover"], ["Reverse Camera"], ["Indoor Lamp Center"],
  ["Indoor Lamp Front"], ["Radio"], ["DVD"], ["USB"], ["F/R Seat Set (Patch Marks)"], ["A/C"], ["Blower"],
  ["Dash Board Check Indicators"], ["Front Sensor"], ["Smart Function Steering Wheel"], ["Dickey Open Switch"], ["Hand Brake"],
  ["Seat Belt"], ["Battery Level"], ["Carpets"], ["Speakers - Front", "LR"], ["Speakers - Rear", "LR"],
  ["Center Glass Lock Button"], ["Glass Dust Particle"], ["Door Shutter (Front)", "LR"],
];
const SHEET_RIGHT: SheetItem[] = [
  ["Door Shutter (Rear)", "LR"], ["Door Handle (F/R)", "LR"], ["Paint Dust Mark"], ["Pinhole"], ["Center Mirror"], ["Horn"],
  ["Dickey Lamp"], ["Spare Wheel"], ["Jack"], ["Jack Handle"], ["Air Pump"], ["Tool Kit"], ["Gum"], ["Dickey Badge"], ["Aerial"],
  ["Windscreen (Damage or Not Damage)"], ["Rear Glass"], ["Rear Wiper Arm"], ["Security System"], ["Reverse Sensor"],
  ["Battery Model"], ["Wheel Brush"], ["Rear Water Arm"], ["Rear Water Nipple"], ["Petrol Cup"], ["Smart Keys (Lock)"],
  ["Smart Keys (Unlock)"], ["Smart Keys (Dickey)"], ["Lighter"], ["Smart Keys (Side Door)"],
];

const SHEET_CSS = `
@page { size: A4; margin: 8mm; }
.pr .invs { font-family: Arial, Helvetica, sans-serif; font-size: 10px; }
.pr .invs ~ .foot { display: none; }
.pr .invs-head { display: grid; grid-template-columns: 1.25fr 1fr 34mm; gap: 0 10px; align-items: start; margin-bottom: 4mm; }
.pr .invs-head div div { padding: 1.2mm 0; text-transform: uppercase; font-size: 10.5px; }
.pr .invs-head img { width: 34mm; max-height: 24mm; object-fit: contain; }
.pr .invs-cols { display: grid; grid-template-columns: 1fr 1fr; gap: 6mm; align-items: start; }
.pr .invs table { border-collapse: collapse; width: 100%; }
.pr .invs th, .pr .invs td { border: 1px solid #333; padding: 0 3px; height: 3.85mm; font-size: 9px; line-height: 1; font-weight: 400; color: #111; }
.pr .invs th { text-align: center; }
.pr .invs td.sd { width: 7mm; text-align: center; font-size: 8.4px; } .pr .invs td.ck, .pr .invs th.ck { width: 6.5mm; } .pr .invs td.rm { width: 9mm; }
.pr .invs .pct td { height: 4.4mm; } .pr .invs .pct td.v { width: 22mm; } .pr .invs .pct td.u { width: 8mm; text-align: center; }
.pr .invs .dmg { border: 1px solid #333; margin-top: 4mm; padding: 1mm 2mm 2mm; }
.pr .invs .dmg b { display: block; text-align: center; font-size: 9.5px; margin-bottom: 1mm; }
.pr .invs .dmg .diagram { height: 66mm; }
.pr .invs .line { display: grid; grid-template-columns: 1fr 1fr; gap: 6mm; margin-top: 3mm; }
.pr .invs .line table td { height: 5.2mm; } .pr .invs .line td.k { width: 26mm; }
.pr .invs .disc { display: grid; grid-template-columns: 1fr 44mm; gap: 6mm; align-items: center; margin-top: 2mm; font-size: 8.8px; line-height: 1.45; }
.pr .invs .gauge { border: 1px solid #333; padding: 1mm; }
.pr .invs .hint { background: #FFF7D6; border: 1px solid #E5C766; padding: 6px 10px; margin-bottom: 10px; font-size: 12px; font-family: inherit; }
@media print { .pr .invs .hint { display: none; } }
`;

function SheetTable({ items }: { items: SheetItem[] }) {
  const rows: ReactNode[] = [];
  items.forEach(([name, sides], i) => {
    const checks = <><td className="ck" /><td className="ck" /><td className="ck" /><td className="ck" /><td className="rm" /></>;
    if (sides === "LHRH") {
      rows.push(<tr key={i + "a"}><td rowSpan={2}>{name}</td><td className="sd">L/H</td>{checks}</tr>);
      rows.push(<tr key={i + "b"}><td className="sd">R/H</td>{checks}</tr>);
    } else rows.push(<tr key={i}><td>{name}</td><td className="sd">{sides === "LR" ? "L/R" : ""}</td>{checks}</tr>);
  });
  return (
    <table>
      <thead>
        <tr><th rowSpan={2} colSpan={2}>Item</th><th colSpan={2}>Advisor</th><th colSpan={2}>W/Foreman</th><th rowSpan={2} /></tr>
        <tr><th className="ck">OK</th><th className="ck">NO</th><th className="ck">OK</th><th className="ck">NO</th></tr>
      </thead>
      <tbody>{rows}</tbody>
    </table>
  );
}

function FuelGauge() {
  const ticks = Array.from({ length: 17 }, (_, i) => {
    const a = Math.PI * (1 - i / 16);
    const r1 = 30, r2 = i % 4 === 0 ? 22 : 25;
    return <line key={i} x1={50 + r1 * Math.cos(a)} y1={40 - r1 * Math.sin(a)} x2={50 + r2 * Math.cos(a)} y2={40 - r2 * Math.sin(a)} stroke="#111" strokeWidth={i % 4 === 0 ? 2.4 : 1.4} />;
  });
  return (
    <svg viewBox="0 0 100 48" width="100%" role="img" aria-label="Fuel gauge">
      {ticks}
      <rect x="45.5" y="25" width="7" height="9" rx="1" fill="none" stroke="#111" strokeWidth="1.2" />
      <rect x="47" y="26.5" width="4" height="3" fill="#111" />
      <path d="M52.5 28 h2 v5 a1 1 0 0 0 2 0 v-6 l-2 -2" fill="none" stroke="#111" strokeWidth="1" />
      <text x="12" y="46" fontSize="7" fontFamily="Arial">E</text><text x="84" y="46" fontSize="7" fontFamily="Arial">F</text>
    </svg>
  );
}

function InventorySheetPrint() {
  const { id } = useParams();
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const [logo, setLogo] = useState(true);
  const j = job.data;
  return (
    <Frame title="VEHICLE INVENTORY" number={j?.jobNo ?? ""} back={`/jobs/${id}`} bare>
      <style>{SHEET_CSS}</style>
      {!j ? <div className="loading">Loading...</div> : (
        <div className="invs">
          <div className="hint">Print this sheet, check the vehicle with the customer and get both signatures. Then scan or photograph the signed sheet and upload it on the job under Documents as "Vehicle inventory sheet".</div>
          <div className="invs-head">
            <div>
              <div>Customer: {j.customer.name}</div>
              <div>Address: {j.customer.address || ""}</div>
              <div>Contact no: {j.customer.phone}</div>
              <div style={{ textTransform: "none" }}>Ins com: {j.insurer?.name ?? ""}</div>
            </div>
            <div>
              <div>Vehicle no: {j.vehicle.province} {j.vehicle.plateNo}</div>
              <div>Make: {j.vehicle.make}</div>
              <div>Job no: {j.jobNo}</div>
            </div>
            {logo ? <img src="/api/garage/logo" alt="" onError={() => setLogo(false)} /> : <span />}
          </div>
          <div className="invs-cols">
            <SheetTable items={SHEET_LEFT} />
            <div>
              <table className="pct" style={{ marginBottom: "3mm" }}>
                <tbody>
                  <tr><td>Petrol Limit</td><td className="v" /><td className="u">%</td></tr>
                  <tr><td>Tyre</td><td className="v" /><td className="u">%</td></tr>
                </tbody>
              </table>
              <SheetTable items={SHEET_RIGHT} />
              <div className="dmg"><b>Vehicle Outside Damages</b><CarDiagram body={j.bodyType} marks={{}} height="66mm" /></div>
            </div>
          </div>
          <div className="line">
            <table><tbody><tr><td className="k">Service Advisor</td><td className="k">Name</td><td>{j.advisorName ?? ""}</td></tr></tbody></table>
            <table><tbody><tr><td className="k">Signature</td><td /></tr></tbody></table>
          </div>
          <div className="disc">
            <div>
              Our Company does not take responsibility for the extra items in the vehicle. And it is the customer's responsibility to carry or protect them.<br />
              (වාහනයේ ඇති අමතර භාණ්ඩ පිළිබඳ වගකීම අප ආයතනය භාර නොගන්නා අතර ඒවා රැගෙන යාම හෝ ආරක්ෂා කර ගැනීම පාරිභෝගිකයා සතු වගකීමකි.)<br />
              Check that all the above data are correct and sign.<br />
              (ඉහත දත්ත නිවැරදි බවට බලා අත්සන් කරන්න.)
            </div>
            <div className="gauge"><FuelGauge /></div>
          </div>
          <div className="line">
            <table><tbody><tr><td className="k">Customer</td><td className="k">Name</td><td>{j.customer.name}</td></tr></tbody></table>
            <table><tbody><tr><td className="k">Signature</td><td /></tr></tbody></table>
          </div>
        </div>
      )}
    </Frame>
  );
}

const QUOTE_CSS = `
.pr .pq .qmeta { display: flex; justify-content: space-between; font-weight: 700; margin: 6px 0 4px; }
.pr .dq { font-size: 13px; }
.pr .dq-head { display: grid; grid-template-columns: 1fr auto 1.3fr; gap: 18px; align-items: end; margin-bottom: 14px; }
.pr .dq-meta { display: grid; gap: 6px; }
.pr .dq-meta div { display: flex; gap: 8px; border-bottom: 1px dotted #888; padding-bottom: 2px; }
.pr .dq-meta span { width: 80px; color: #444; }
.pr .dq-title { text-align: center; display: grid; gap: 6px; }
.pr .dq-title b { font-size: 20px; letter-spacing: .02em; }
.pr .dq-title span { font-size: 24px; font-weight: 700; font-variant-numeric: tabular-nums; }
.pr .dq-dealer { font-size: 12px; line-height: 1.45; }
.pr .dq-banner { display: block; width: 100%; max-width: 92mm; max-height: 44mm; object-fit: contain; margin-left: auto; }
.pr .dq-rate { font-size: 10.5px; color: #444; margin-right: 8px; font-variant-numeric: tabular-nums; }
.pr .dq-name { font-size: 24px; font-weight: 800; font-style: italic; line-height: 1.1; margin-bottom: 4px; }
.pr .dq table { width: 100%; border-collapse: collapse; }
.pr .dq th { background: #e8e8e8; border: 1px solid #333; padding: 7px 8px; text-align: left; }
.pr .dq td { border-left: 1px solid #333; border-right: 1px solid #333; padding: 6px 8px; height: 26px; }
.pr .dq tbody tr:last-child td { border-bottom: 1px solid #333; }
.pr .dq tfoot td { border: 1px solid #333; padding: 8px; }
.pr .dq .c { text-align: center; }
.pr .dq-notes { margin-top: 10px; }
.pr .dq-foot { display: flex; justify-content: space-between; align-items: end; margin-top: 28px; font-size: 12px; font-weight: 600; }
.pr .dq-sign { border-top: 1px dotted #333; padding-top: 4px; min-width: 180px; text-align: center; font-weight: 500; }
`;

/**
 * The spare parts quotation the garage sends for the assessor's evaluation: the parts he marked to buy, the garage's
 * price for each and the shop it was checked with. It prints a quotation saved on the Purchasing page.
 */
/**
 * The parts quotation the insurer sees. It goes out in the parts dealer's name (set in Settings), laid out like the
 * dealer's own quotation book, with his running number. Nothing on it names the garage.
 */
function PartsQuotationPrint() {
  const { id } = useParams();
  const [sp] = useSearchParams();
  const nav = useNavigate();
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const pur = useQuery({ queryKey: ["job-purchasing", id], queryFn: () => api.get<JobPurchasing>(`/api/jobs/${id}/purchasing`) });
  const profile = useQuery({ queryKey: ["profile"], queryFn: () => api.get<Profile>("/api/settings/profile") });
  const j = job.data, d = pur.data, p = profile.data;
  const want = Number(sp.get("no"));
  const q = d ? (d.quotations.find((x) => x.no === want) ?? d.quotations[d.quotations.length - 1]) : undefined;
  const dealer = p ? (p.quoteName ? { name: p.quoteName, address: p.quoteAddress, phone: p.quotePhone, email: p.quoteEmail, reg: p.quoteRegNo }
    : { name: p.name, address: p.address, phone: p.phones, email: p.email, reg: p.registrationNo }) : null;
  const rows = q ? Math.max(12, q.lines.length) : 0;
  // The dealer's logo, when one is saved in Settings; without it the dealer's name stands alone.
  const [dealerLogo, setDealerLogo] = useState(true);
  return (
    <div className="pr">
      <style>{CSS}{QUOTE_CSS}</style>
      <div className="prbar">
        <button className="btn" onClick={() => ((window.history.state?.idx ?? 0) > 0 ? nav(-1) : nav(`/purchasing/${id}`))}><ArrowLeft size={16} />Back</button>
        <button className="btn pri" onClick={() => window.print()}><Printer size={16} />Print or save as PDF</button>
      </div>
      <div className="sheet">
        {!j || !d || !dealer ? <div className="loading">Loading...</div> : !q ? <p>No quotation has been saved for this job yet. Make one on the Purchasing page.</p> : (
          <div className="dq">
            <div className="dq-head">
              <div className="dq-meta">
                <div><span>Date</span><b>{fmtDate(q.sentOn)}</b></div>
                <div><span>Vehicle No</span><b>{j.vehicle.province} {j.vehicle.plateNo}</b></div>
                <div><span>Model</span><b>{`${j.vehicle.make} ${j.vehicle.model}`.trim()}</b></div>
                {j.claimNo ? <div><span>Claim No</span><b>{j.claimNo}</b></div> : null}
              </div>
              <div className="dq-title"><b>QUOTATION</b><span>{q.quoteNo ?? `${j.jobNo}/Q${q.no}`}</span></div>
              {/* The dealer's own heading (Settings, Dealer logo) carries his name, hot line and address, so it replaces the typed details. */}
              {dealerLogo ? <div className="dq-dealer"><img className="dq-banner" src="/api/garage/logo?slot=5" alt={dealer.name} onError={() => setDealerLogo(false)} />
                {dealer.reg ? <div>Business Reg. No {dealer.reg}</div> : null}</div> : (
              <div className="dq-dealer">
                <div className="dq-name">{dealer.name}</div>
                {dealer.phone ? <div><b>Hot Line: {dealer.phone}</b></div> : null}
                {dealer.address ? <div>{dealer.address}</div> : null}
                {dealer.email ? <div>{dealer.email}</div> : null}
                {dealer.reg ? <div>Business Reg. No {dealer.reg}</div> : null}
              </div>)}
            </div>
            <table>
              <thead><tr><th style={{ width: 54 }}>Qty</th><th>Description</th><th className="r" style={{ width: 130 }}>Amount</th></tr></thead>
              <tbody>
                {Array.from({ length: rows }, (_, i) => q.lines[i]).map((l, i) => (
                  <tr key={l?.lineId ?? `e${i}`}>
                    <td className="c">{l ? l.quantity : ""}</td>
                    {/* One rate column next to the amount invited mistakes on single items; the rate only shows, small, when there is more than one. */}
                    <td>{l ? <>{l.quantity > 1 ? <span className="dq-rate">{l.quantity} x {fmt2(l.price / l.quantity)}</span> : null}{l.description}{l.basis !== "None" ? ` (${l.basis})` : ""}</> : ""}</td>
                    <td className="r">{l ? fmt2(l.price) : ""}</td>
                  </tr>
                ))}
              </tbody>
              <tfoot><tr><td colSpan={2} className="r"><b>TOTAL AMOUNT</b></td><td className="r"><b>{fmt2(q.total)}</b></td></tr></tfoot>
            </table>
            {q.notes ? <div className="dq-notes">{q.notes}</div> : null}
            <div className="dq-foot">
              <div>{p?.quoteName ? p.quoteFooter : ""}</div>
              <div className="dq-sign">Authorized Signature</div>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}

type OrderPrint = { order: OrderView; jobId: number; jobNo: string; province: string; plateNo: string; vehicle: string };

/** A purchase order to a shop, for the parts of one job. Some shops ask for one before they hand over the parts. */
function PurchaseOrderPrint() {
  const { id } = useParams();
  const q = useQuery({ queryKey: ["purchase-order", id], queryFn: () => api.get<OrderPrint>(`/api/purchase-orders/${id}`) });
  const x = q.data;
  return (
    <Frame title="PURCHASE ORDER" number={x?.order.orderNo ?? ""} back={x ? `/purchasing/${x.jobId}` : "/purchasing"}>
      <style>{QUOTE_CSS}</style>
      {!x ? <div className="loading">Loading...</div> : (
        <div className="pq">
          <div className="qmeta"><span>To: {x.order.supplier}{x.order.supplierPhone ? `, ${x.order.supplierPhone}` : ""}</span><span>Date {fmtDate(x.order.date)}</span></div>
          <div className="qmeta" style={{ fontWeight: 500 }}><span>For job {x.jobNo}, vehicle {x.province}-{x.plateNo}, {x.vehicle}</span>{x.order.cancelled ? <span>CANCELLED</span> : null}</div>
          <table>
            <thead><tr><th style={{ width: 40 }}>No.</th><th>Spare part</th><th className="r" style={{ width: 60 }}>Qty</th><th className="r" style={{ width: 100 }}>Price</th><th className="r" style={{ width: 110 }}>Amount</th></tr></thead>
            <tbody>
              {x.order.lines.map((l, i) => (
                <tr key={l.lineId}><td>{i + 1}</td><td>{l.description}</td><td className="r">{l.quantity}</td><td className="r">{fmt2(l.price)}</td><td className="r">{fmt2(l.price * l.quantity)}</td></tr>
              ))}
            </tbody>
          </table>
          <div className="total"><div className="g"><span>Total</span><span>{fmt2(x.order.total)}</span></div></div>
          <div className="notes">Please supply the parts above for the job and vehicle shown. Put the purchase order number on your bill.{x.order.notes ? ` ${x.order.notes}` : ""}</div>
          <div className="boxes"><div>Ordered by</div><div>Approved by</div><div>Garage seal</div></div>
        </div>
      )}
    </Frame>
  );
}

const COSTING_CSS = `
.pr .cs { font-size: 10.6px; }
.pr .cs-head { display: grid; grid-template-columns: 1fr 1fr 44mm; gap: 2px 12px; align-items: start; }
.pr .cs-head div { padding: 2px 0; } .pr .cs-head span { font-weight: 600; margin-right: 6px; }
.pr .cs-head img { max-height: 20mm; max-width: 44mm; justify-self: end; grid-row: 1 / span 4; grid-column: 3; }
.pr .cs-title { text-align: center; font-family: "Times New Roman", Times, serif; font-weight: 700; font-size: 19px; letter-spacing: .5px; margin: 6px 0 4px; }
.pr .cs-cols { display: grid; grid-template-columns: 1fr 1fr; gap: 5mm; }
.pr .cs table { border: 1px solid #222; }
.pr .cs th, .pr .cs td { border: 1px solid #555; padding: 0 3px; height: 5.1mm; font-size: 9.8px; line-height: 1.15; vertical-align: middle; }
.pr .cs th { font-family: "Times New Roman", Times, serif; font-style: italic; font-size: 9.4px; text-align: center; color: #222; border-bottom: 1px solid #222; }
.pr .cs th.part { font-style: normal; font-size: 11.5px; font-weight: 700; letter-spacing: .3px; }
.pr .cs td.d { text-align: right; font-weight: 700; width: 16mm; white-space: nowrap; } .pr .cs td.n { text-align: right; width: 18mm; }
.pr .cs td.rt { text-align: right; width: 11mm; } .pr .cs td.am { text-align: right; width: 15mm; }
.pr .cs tr.h td { font-weight: 700; text-align: center; text-decoration: underline; }
.pr .cs tr.c td { font-weight: 700; text-align: center; }
.pr .cs tr.t td { font-weight: 700; text-align: right; }
.pr .cs .sig { display: grid; grid-template-columns: 1fr 1fr; gap: 20mm; margin-top: 12mm; padding: 0 8mm; text-align: center; }
.pr .cs .sig div { border-top: 1px dotted #333; padding-top: 3px; font-weight: 600; }
`;

type Cell = { key: string; el: ReactNode };

function CostingPrint() {
  const { id } = useParams();
  const [q] = useSearchParams();
  const filled = q.get("filled") === "1";
  const nav = useNavigate();
  const me = useQuery({ queryKey: ["me"], queryFn: () => api.get<Me>("/api/me"), retry: false });
  const sheet = useQuery({ queryKey: ["costing", id], queryFn: () => api.get<CostSheetView>(`/api/jobs/${id}/costing`), enabled: !!me.data });
  const [logo, setLogo] = useState(true);
  if (me.isLoading || sheet.isLoading) return <div className="loading">Loading...</div>;
  if (!me.data) return <div className="empty">Please sign in first, then open the printout again.</div>;
  if (sheet.error) return <div className="empty">{(sheet.error as Error).message}</div>;
  const c = sheet.data!;
  const h = c.header;
  const n = (v: number | null | undefined) => (filled && v ? String(+v.toFixed(3)) : "");
  const money = (v: number | null | undefined) => (filled && v ? fmt2(v) : "");

  const line = (l: SheetLine, prev?: SheetLine): Cell => ({
    key: `${l.part}-${l.rowId ?? "i" + l.stockItemId}`,
    el: <>
      <td>{prev && prev.label === l.label && l.detail ? "" : l.label}</td>
      <td className="d">{l.kind === "Paint" ? (filled ? l.colourCode : "") : l.detail}</td>
      <td className="n">{l.kind === "Charge" ? money(l.chargeAmount) : n(l.quantity)}</td>
    </>,
  });
  const blank = (key: string, text = ""): Cell => ({ key, el: <><td>{text}</td><td className="d" /><td className="n" /></> });
  const head = (key: string, text: string, right = ""): Cell => ({ key, el: <><td colSpan={2} style={{ fontWeight: 700, textAlign: "center", textDecoration: "underline" }}>{text}</td><td className="n" style={{ textAlign: "center", fontStyle: "italic", fontWeight: 700 }}>{right}</td></> });
  const part = (lines: SheetLine[], extraBlank: number, prefix: string) => {
    const out: Cell[] = [];
    const printed = filled ? lines : lines.filter((l) => l.rowId != null);
    printed.forEach((l, i) => {
      if (l.kind === "Paint" && printed[i - 1]?.kind !== "Paint") out.push({ key: `${prefix}-code`, el: <><td /><td className="d" style={{ textAlign: "center" }}>Code</td><td className="n" /></> });
      out.push(line(l, printed[i - 1]));
    });
    for (let i = 0; i < extraBlank; i++) out.push(blank(`${prefix}-b${i}`));
    return out;
  };
  const labourRows = (sec: "Mechanical" | "Denting", title: string, rows: number) => {
    const l = c.labour.find((x) => x.section === sec);
    const out: Cell[] = [head(`${sec}-h`, title, "Charges")];
    const typed = filled ? l?.lines ?? [] : [];
    const shown = typed.length ? typed : filled && l?.amount ? [{ description: l.note || "As set on the work order", amount: l.amount }] : [];
    shown.forEach((x, i) => out.push({ key: `${sec}-${i}`, el: <><td colSpan={2}>* {x.description}</td><td className="n">{fmt2(x.amount)}</td></> }));
    for (let i = shown.length; i < rows; i++) out.push({ key: `${sec}-b${i}`, el: <><td colSpan={2}>*</td><td className="n" /></> });
    return out;
  };
  const painting = c.labour.find((x) => x.section === "Painting");

  const left: Cell[] = [...part(c.paint, 2, "p")];
  if (painting) left.push({ key: "pl", el: <><td colSpan={2}>Painted panels{filled ? `: ${painting.note.replace(/ at the panel rates$/, "")}` : ""}</td><td className="n" /></> });
  const right: Cell[] = [...part(c.denting, 4, "d"), head("ins-h", "Insurance Other Consumable Cost (50%)"), ...part(c.insurance, 1, "i"),
    ...labourRows("Mechanical", "Mechanical Section (Labour)", 3), ...labourRows("Denting", "Denting and Tinkering (Labour)", 2)];
  while (left.length < right.length) left.push(blank(`pad-l${left.length}`));
  while (right.length < left.length) right.push(blank(`pad-r${right.length}`));
  const names = (who: string, people: string[]): Cell[] => [
    { key: `${who}-n`, el: <><td colSpan={2} style={{ fontWeight: 700, textAlign: "center" }}>{who.toUpperCase()} NAME</td><td>{people.join(", ")}</td></> },
    { key: `${who}-s`, el: <><td colSpan={2} style={{ fontWeight: 700, textAlign: "center" }}>{who.toUpperCase()} SIGNATURE</td><td style={{ color: "#999" }}>....................</td></> },
  ];
  // Quantities only: rates are kept by stores and the amounts are worked out when the sheet is typed in.
  left.push(...names("Painter", filled ? c.painters : []));
  right.push(...names("Denter", filled ? c.denters : []));

  const table = (title: string, rows: Cell[]) => (
    <table>
      <thead>
        <tr><th colSpan={3} className="part">{title}</th></tr>
        <tr><th colSpan={2}>Item</th><th>Qty</th></tr>
      </thead>
      <tbody>{rows.map((r) => <tr key={r.key}>{r.el}</tr>)}</tbody>
    </table>
  );
  return (
    <div className="pr">
      <style>{CSS}{COSTING_CSS}</style>
      <div className="prbar">
        <button className="btn" onClick={() => ((window.history.state?.idx ?? 0) > 0 ? nav(-1) : nav(`/jobs/${id}/costing`))}><ArrowLeft size={16} />Back</button>
        <button className="btn pri" onClick={() => window.print()}><Printer size={16} />Print or save as PDF</button>
      </div>
      <div className="sheet cs">
        <div className="cs-head">
          <div><span>CUSTOMER:</span>{h.customer}</div><div><span>VEHICLE NO:</span>{h.province}-{h.plateNo}</div>
          {logo ? <img src="/api/garage/logo" alt="" onError={() => setLogo(false)} /> : <div />}
          <div><span>ADDRESS:</span>{h.address}</div><div><span>MAKE:</span>{h.make}</div>
          <div><span>CONTACT NO:</span>{h.phone}</div><div />
          <div><span>INS COM:</span>{h.insurer}</div><div><span>JOB NO:</span>{h.jobNo}</div>
        </div>
        <div className="cs-title">COSTING SHEET</div>
        <div className="cs-cols">{table("PAINT SECTION", left)}{table("DENTING SECTION", right)}</div>
        <div className="sig"><div>Store keeper</div><div>Workshop manager</div></div>
        {filled ? <div className="foot"><span>Typed in by {c.enteredBy ?? "-"}{c.lockedBy ? `, locked by ${c.lockedBy}` : ""}</span><span>Workshop Desk by Velkora Systems</span></div> : null}
      </div>
    </div>
  );
}

/** The salvage report: the replaced parts chosen to hand back to the insurer, on the letterhead, for signing. */
function SalvagePrint() {
  const { id } = useParams();
  const q = useQuery({ queryKey: ["salvage-report", id], queryFn: () => api.get<SalvageReportPrint>(`/api/salvage-reports/${id}`) });
  const d = q.data;
  return (
    <Frame title="SALVAGE REPORT" number={d ? `${d.jobNo} / SR${d.report.number}` : ""} back={d ? `/jobs/${d.jobId}?tab=parts` : "/jobs"}>
      {!d ? <div className="loading">{q.error ? (q.error as Error).message : "Loading..."}</div> : (
        <>
          {d.report.cancelled ? <div style={{ border: "2px solid #B42318", color: "#B42318", padding: "4px 10px", fontWeight: 700, marginBottom: 8 }}>CANCELLED</div> : null}
          <div className="meta">
            <div><span>Vehicle no.</span><b>{d.province}-{d.plateNo}</b></div><div><span>Job no.</span>{d.jobNo}</div>
            <div><span>Make</span>{d.make}</div><div><span>Customer</span>{d.customer}</div>
            <div><span>Insurer</span>{d.insurer || "-"}</div><div><span>Claim no.</span>{d.claimNo || "-"}</div>
            {d.policyNo ? <div><span>Policy no.</span>{d.policyNo}</div> : null}
            {d.accidentDate ? <div><span>Accident date</span>{fmtDate(d.accidentDate)}</div> : null}
            <div><span>Date</span>{fmtDate(d.report.date)}</div>
          </div>
          <p style={{ margin: "10px 0 8px" }}>The replaced parts listed below were removed from the vehicle above and are handed over to the insurer.</p>
          <table>
            <thead><tr><th style={{ width: 40 }}>No.</th><th>Description</th><th style={{ width: 60 }} className="r">Qty</th><th style={{ width: 150 }}>Remarks</th></tr></thead>
            <tbody>{d.report.lines.map((l, i) => <tr key={l.lineId}><td>{i + 1}</td><td>{l.description}</td><td className="r">{l.quantity}</td><td className="blank" /></tr>)}</tbody>
          </table>
          {d.report.note ? <p style={{ marginTop: 8 }}>{d.report.note}</p> : null}
          <div className="boxes" style={{ gridTemplateColumns: "1fr 1fr 1fr", marginTop: 18 }}><div>Handed over by</div><div>Received by (insurer or assessor)</div><div>Date and signature</div></div>
        </>
      )}
    </Frame>
  );
}

const LETTER_CSS = `
.pr .ltr { font-size: 13.4px; line-height: 1.6; min-height: 250mm; }
.pr .ltr .lh { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #1B2026; padding-bottom: 8px; margin-bottom: 16mm; }
.pr .ltr .lh img { max-height: 56px; max-width: 70mm; } .pr .ltr .lh .g { text-align: right; font-size: 11.5px; color: #444; line-height: 1.45; }
.pr .ltr .from { margin-bottom: 8mm; } .pr .ltr .to { margin: 8mm 0 9mm; white-space: pre-line; }
.pr .ltr h4 { font-size: 13.6px; margin: 6mm 0 4mm; text-decoration: underline; }
.pr .ltr p { margin: 0 0 4mm; text-align: justify; }
.pr .ltr .acct { margin: 2mm 0 6mm 10mm; } .pr .ltr .acct div { display: grid; grid-template-columns: 34mm 1fr; }
.pr .ltr ol { margin: 0 0 6mm 4mm; } .pr .ltr .sig { margin-top: 18mm; } .pr .ltr .sig .dots { letter-spacing: 1px; }
`;

const longDate = (iso: string) => new Date(iso + "T00:00").toLocaleDateString("en-GB", { day: "numeric", month: "long", year: "numeric" });

/** A letter to the insurer, filled in from the job card. The customer's letters carry no garage letterhead. */
function LetterPrint() {
  const { id } = useParams();
  const [q] = useSearchParams();
  const nav = useNavigate();
  const kind = (q.get("kind") ?? "claim-release") as LetterKind;
  const date = q.get("date") || todayIso();
  const partIds = (q.get("parts") ?? "").split(",").filter(Boolean).map(Number);
  const me = useQuery({ queryKey: ["me"], queryFn: () => api.get<Me>("/api/me"), retry: false });
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`), enabled: !!me.data });
  const profile = useQuery({ queryKey: ["profile"], queryFn: () => api.get<Profile>("/api/settings/profile"), enabled: !!me.data });
  const lc = useLetterClaim(job.data, q.get("claim") ? Number(q.get("claim")) : null);
  const parts = useInsuredParts(job.data, lc.claim?.estimateId ?? null).filter((x) => partIds.includes(x.id));
  const [logo, setLogo] = useState(true);
  const record = useMutation({ mutationFn: () => api.post(`/api/jobs/${id}/letters`, { kind, parts: parts.map((x) => x.description) }) });
  const letter = LETTERS.find((l) => l.kind === kind);
  const lh = useLetterhead();
  useEffect(() => {
    const after = () => record.mutate();
    window.addEventListener("afterprint", after);
    return () => window.removeEventListener("afterprint", after);
  });
  if (me.isLoading || job.isLoading || profile.isLoading) return <div className="loading">Loading...</div>;
  if (!me.data) return <div className="empty">Please sign in first, then open the letter again.</div>;
  if (!job.data || !profile.data || !letter) return <div className="empty">This letter can't be made.</div>;
  const j = job.data, p = profile.data;
  const plate = j.vehicle.plateNo;
  const car = `${j.vehicle.make} ${j.vehicle.model}`.trim();
  const insurerAddress = lc.address;
  const garage = p.name;
  const account = (
    <div className="acct">
      <div><span>Account name</span><b>{p.bankAccountName || garage}</b></div>
      <div><span>Account number</span><b>{p.bankAccountNo}</b></div>
      <div><span>Bank</span><span>{p.bankName}</span></div>
      {p.bankBranch ? <div><span>Branch</span><span>{p.bankBranch}</span></div> : null}
    </div>
  );
  const claim = lc.claim?.claimNo ? `, claim number ${lc.claim.claimNo}` : "";
  const body: Record<LetterKind, { subject: string; text: ReactNode }> = {
    "claim-release": { subject: `Request to release the insurance claim to ${garage}, vehicle no. ${plate}`, text: <>
      <p>I kindly request you to release the insurance claim for the repair of my vehicle, {car}, registration number {plate}{claim}, to {garage}. Please deposit the claim amount to the following account.</p>
      {account}<p>I confirm that I have no objection to the payment being released to {garage}.</p></> },
    "claim-and-towing": { subject: `Request to release the insurance claim and towing charges, vehicle no. ${plate}`, text: <>
      <p>I kindly request you to pay my insurance claim amount and the towing charges to {garage}, for the repair of my vehicle, {car}, registration number {plate}{claim}. Please deposit the amount to the following account.</p>
      {account}<p>I confirm that I have no objection to the payment being released to {garage}.</p></> },
    "towing-release": { subject: `Request for release of carrier towing charges, vehicle no. ${plate}`, text: <>
      <p>I kindly request you to release the approved insurance claim payment for the carrier towing charges incurred for my insured vehicle, {plate}{claim}, and to remit the payment directly to {garage}.</p>
      <p>Please deposit the approved amount to the following bank account.</p>{account}
      <p>I would appreciate your prompt assistance in processing and releasing this payment.</p></> },
    "advance-customer": { subject: `Request for advance payment to the repair workshop, vehicle no. ${plate}`, text: <>
      <p>I kindly request you to release an advance payment under my motor insurance claim{claim} directly to {garage}, to carry out the repairs to my {car}, registration number {plate}.</p>
      <p>Please credit the advance to the garage's bank account below.</p>{account}
      <p>I would appreciate your assistance in arranging this payment at your earliest convenience so that the repairs can go ahead without delay.</p></> },
    "advance-garage": { subject: `Requesting an advance payment, vehicle no. ${plate}`, text: <>
      <p>We kindly request you to pay an advance payment for the vehicle {plate} ({car}){claim}, owned by {j.customer.name}, so that we can continue the repairs. Please pay the amount to the account below.</p>
      {account}</> },
    "delivery-order": { subject: `Requesting a delivery order, ${plate} (${car})`, text: <>
      <p>Please be kind enough to arrange a delivery order for the spare parts listed below for the vehicle {plate}{claim}, to our company.</p>
      <ol>{parts.map((x) => <li key={x.id}>{x.description}</li>)}</ol></> },
  };
  const b = body[kind];
  const fromGarage = letter.from === "garage";
  return (
    <div className="pr">
      <style>{CSS}{LETTER_CSS}</style>
      <div className="prbar">
        <button className="btn" onClick={() => ((window.history.state?.idx ?? 0) > 0 ? nav(-1) : nav(`/jobs/${id}/letters`))}><ArrowLeft size={16} />Back</button>
        <button className="btn pri" onClick={() => window.print()}><Printer size={16} />Print or save as PDF</button>
      </div>
      <div className="sheet ltr">
        {fromGarage && !lh.none ? <div style={{ marginBottom: "10mm" }}>{lh.Top}</div> : null}
        {fromGarage && lh.none ? (
          <div className="lh">
            {logo ? <img src="/api/garage/logo" alt="" onError={() => setLogo(false)} /> : <b style={{ fontSize: 18 }}>{garage}</b>}
            <div className="g"><b>{garage}</b><br />{p.address}{p.phones ? <><br />{p.phones}</> : null}{p.email ? <><br />{p.email}</> : null}</div>
          </div>
        ) : fromGarage ? null : (
          <div className="from"><b>{j.customer.name}</b>{j.customer.address ? <><br />{j.customer.address}</> : null}{j.customer.phone ? <><br />{j.customer.phone}</> : null}</div>
        )}
        <div>{longDate(date)}</div>
        <div className="to">{fromGarage ? "" : "The Manager\n"}{insurerAddress}</div>
        <div>Dear Sir/Madam,</div>
        <h4>{b.subject}</h4>
        {b.text}
        <div>Thank you for your kind cooperation.</div>
        <div className="sig">
          <div>Yours faithfully,</div>
          <div className="dots" style={{ marginTop: "14mm" }}>..................................</div>
          {fromGarage ? <div><b>{p.letterSignatory}</b>{p.letterSignatoryTitle ? <><br />{p.letterSignatoryTitle}</> : null}<br />{garage}</div>
            : <div><b>{j.customer.name}</b></div>}
        </div>
        {fromGarage ? lh.Bottom : null}
      </div>
    </div>
  );
}
