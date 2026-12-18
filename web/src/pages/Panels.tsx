import { useEffect, useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useParams } from "react-router-dom";
import { Eraser } from "lucide-react";
import { api } from "../api";
import type { BodyType, Job, PanelWork } from "../types";
import { BODY, BODY_KEY, PANEL_WORK, Plate, can, toast, useMe } from "../ui";
import { Crumbs } from "../ui";
import { JobBar } from "../JobBar";

type Body = { viewBox: string; els: { d: string; p?: string; g?: number; f?: string; w?: number }[]; labels: { x: number; y: number; t: string; a: "middle" | "end" }[] };
type Bodies = Record<string, Body>;

let bodiesCache: Promise<Bodies> | null = null;
const loadBodies = () => (bodiesCache ??= import("../assets/bodies.json").then((m) => m.default as unknown as Bodies));

const PAINTED: PanelWork[] = ["Paint", "DentPaint", "ReplacePaint"];
const WORKS = Object.keys(PANEL_WORK) as PanelWork[];

export function panelName(id: string) {
  const names: Record<string, string> = {
    fbumper: "Front bumper", rbumper: "Rear bumper", bonnet: "Bonnet", windscreen: "Windscreen", roof: "Roof", rearglass: "Rear glass",
    boot: "Boot lid or tailgate", grille: "Grille", fender: "Fender", fdoor: "Front door", rdoor: "Rear door", quarter: "Quarter panel",
    apillar: "A post", bpillar: "B post", cpillar: "C post", fwindow: "Front door glass", rwindow: "Rear door glass", headlamp: "Head lamp", taillamp: "Tail lamp",
    spoiler: "Spoiler", full: "Full paint",
  };
  const [base, side] = id.split("_");
  return `${names[base] ?? base}${side ? (side === "l" ? " LH" : " RH") : ""}`;
}

/** The panels a paint line can be for, in the order they are on the car, front to back. */
export const PAINT_PANELS: string[] = [
  "fbumper", "grille", "bonnet", "fender_l", "fender_r", "apillar_l", "apillar_r", "fdoor_l", "fdoor_r", "bpillar_l", "bpillar_r",
  "rdoor_l", "rdoor_r", "cpillar_l", "cpillar_r", "roof", "quarter_l", "quarter_r", "boot", "spoiler", "rbumper",
];

/**
 * The panel a typed paint line is for, when it is written the way the panel list writes it ("BONNET", "FENDER LH,
 * TOUCH UP", "FULL PAINT"), so a typed line still marks the car diagram. Anything else is a paint line of its own.
 */
export function paintPanelFor(text: string): { panel: string; work: "Paint" | "TouchUp" } | null {
  const t = text.trim().toUpperCase().replace(/\s+/g, " ");
  if (t === "FULL PAINT") return { panel: "full", work: "Paint" };
  const touch = /,? ?TOUCH ?UP$/.test(t);
  const name = touch ? t.replace(/,? ?TOUCH ?UP$/, "").trim() : t;
  const panel = PAINT_PANELS.find((p) => panelName(p).toUpperCase() === name);
  return panel ? { panel, work: touch ? "TouchUp" : "Paint" } : null;
}

/** The car laid out from above with its sides, front and rear. Sideways puts the front on the left, for wide pages. */
export function CarDiagram({ body, marks, onPick, height = "100%", sideways }: { body: BodyType; marks: Record<string, PanelWork>; onPick?: (id: string) => void; height?: string | number; sideways?: boolean }) {
  const [bodies, setBodies] = useState<Bodies | null>(null);
  useEffect(() => { loadBodies().then(setBodies); }, []);
  const b = bodies?.[BODY_KEY[body]];
  if (!b) return <div className="loading">Loading diagram...</div>;
  // Turned a quarter to the left: a point (x, y) is drawn at (y, -x), so the box becomes (y, -(x + w), h, w).
  const [vx, vy, vw, vh] = b.viewBox.split(/\s+/).map(Number);
  const view = sideways ? `${vy} ${-(vx + vw)} ${vh} ${vw}` : b.viewBox;
  return (
    <svg className="diagram" viewBox={view} width="100%" height={height} preserveAspectRatio="xMidYMid meet" role="img" aria-label={`${BODY[body]} diagram`}>
      <g transform={sideways ? "rotate(-90)" : undefined}>
      <defs><pattern id="dent" width="7" height="7" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><line x1="0" y1="0" x2="0" y2="7" stroke="#2C5C96" strokeWidth="2" opacity=".55" /></pattern></defs>
      {b.els.map((el, i) => {
        if (!el.p) return <path key={i} d={el.d} fill={el.f} stroke="#2A3139" strokeWidth={el.w ?? 1.2} strokeLinejoin="round" pointerEvents="none" />;
        const m = marks[el.p];
        const fill = m ? PANEL_WORK[m].fill : el.g ? "#EDF2F6" : "#FFFFFF";
        return (
          <g key={i}>
            <path d={el.d} fill={fill} stroke="#2A3139" strokeWidth={1.5} strokeLinejoin="round" data-panel={el.p} onClick={onPick ? () => onPick(el.p!) : undefined}>
              <title>{panelName(el.p)}{m ? `: ${PANEL_WORK[m].name}` : ""}</title>
            </path>
            {m && PANEL_WORK[m].hatch ? <path d={el.d} fill="url(#dent)" pointerEvents="none" /> : null}
          </g>
        );
      })}
      {b.labels.map((l) => <text key={l.t} x={l.x} y={l.y} textAnchor={sideways ? "middle" : l.a} fontSize={22} fontWeight={600} fill="#7C8690" fontFamily="DM Sans, sans-serif"
        transform={sideways ? `rotate(90 ${l.x} ${l.y})` : undefined}>{l.t}</text>)}
      </g>
    </svg>
  );
}

export function PanelsPage() {
  const { id } = useParams();
  const me = useMe();
  const qc = useQueryClient();
  const editable = can(me, "WorkOrdersEdit") || can(me, "EstimatesEdit");
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const [body, setBody] = useState<BodyType | null>(null);
  const [marks, setMarks] = useState<Record<string, PanelWork>>({});
  const [brush, setBrush] = useState<PanelWork | "clear">("Paint");
  const [dirty, setDirty] = useState(false);

  useEffect(() => {
    if (!job.data || dirty) return;
    setBody(job.data.bodyType);
    setMarks(Object.fromEntries(job.data.panels.map((p) => [p.panelId, p.work])));
  }, [job.data, dirty]);

  const save = useMutation({
    mutationFn: () => api.put<Job>(`/api/jobs/${id}/panels`, { version: job.data!.version, bodyType: body, panels: Object.entries(marks).map(([panelId, work]) => ({ panelId, work })) }),
    onSuccess: (data) => { qc.setQueryData(["job", id], data); setDirty(false); toast("g", "Panels saved."); },
    onError: (e) => toast("r", (e as Error).message),
  });

  const pick = (pid: string) => {
    if (!editable) return;
    setDirty(true);
    setMarks((m) => {
      const next = { ...m };
      if (brush === "clear" || next[pid] === brush) delete next[pid]; else next[pid] = brush;
      return next;
    });
  };
  const list = useMemo(() => Object.entries(marks).sort(([a], [b]) => a.localeCompare(b)), [marks]);
  const painted = list.filter(([, w]) => PAINTED.includes(w)).length;
  const touchUps = list.filter(([, w]) => w === "TouchUp").length;

  if (job.isLoading || !body) return <div className="loading">Loading...</div>;
  if (job.error || !job.data) return <div className="note r">{(job.error as Error)?.message}</div>;
  const j = job.data;

  return (
    <>
      <JobBar jobId={id} />
      <div className="ph"><div><Crumbs items={[["Job cards", "/jobs"], [j.jobNo, `/jobs/${j.id}`], ["Car diagram"]]} />
        <div className="row" style={{ gap: 12 }}><h1>Mark the panels</h1><Plate province={j.vehicle.province} no={j.vehicle.plateNo} /><span className="muted">{j.vehicle.make} {j.vehicle.model}</span></div>
        <p>Choose the work, then click the panels. Click a panel again to clear it.</p></div>
        <div className="acts">
          {editable ? <button className="btn pri" disabled={!dirty || save.isPending} onClick={() => save.mutate()}>Save panels</button> : null}</div></div>
      <div className="grid" style={{ gridTemplateColumns: "470px minmax(0,1fr)", alignItems: "start" }}>
        <div className="panel" style={{ padding: 12, height: 640 }}><CarDiagram body={body} marks={marks} onPick={pick} /></div>
        <div style={{ display: "flex", flexDirection: "column", gap: 14 }}>
          <div className="panel" style={{ padding: "14px 18px" }}>
            <h3 style={{ fontSize: 15 }}>Vehicle type</h3>
            <div className="seg" style={{ display: "flex", marginTop: 10, flexWrap: "wrap" }}>
              {(Object.keys(BODY) as BodyType[]).map((b) => <button key={b} className={b === body ? "on" : ""} disabled={!editable}
                onClick={() => { setBody(b); setDirty(true); }}>{BODY[b]}</button>)}
            </div>
          </div>
          {editable ? (
            <div className="panel" style={{ padding: "14px 18px" }}>
              <h3 style={{ fontSize: 15 }}>Work to mark</h3>
              <div className="row legend" style={{ flexWrap: "wrap", marginTop: 10 }}>
                {WORKS.map((w) => (
                  <button key={w} className={`btn sm ${brush === w ? "pri" : ""}`} onClick={() => setBrush(w)}>
                    <i style={{ background: PANEL_WORK[w].fill, border: "1px solid #2A3139" }} />{PANEL_WORK[w].name}</button>
                ))}
                <button className={`btn sm ${brush === "clear" ? "pri" : ""}`} onClick={() => setBrush("clear")}><Eraser size={14} />Clear</button>
              </div>
            </div>
          ) : null}
          <div className="panel">
            <div className="hd"><h3>Marked panels</h3><div className="r">{list.length} panels, {painted} to paint{touchUps ? `, ${touchUps} touch-up${touchUps === 1 ? "" : "s"}` : ""}</div></div>
            {list.length === 0 ? <div className="empty">No panels marked.</div> : (
              <table className="t"><tbody>
                {list.map(([pid, w]) => <tr key={pid}><td><b>{panelName(pid)}</b></td><td><span className="row" style={{ gap: 8 }}><i className="legendsq" style={{ background: PANEL_WORK[w].fill, width: 12, height: 12 }} />{PANEL_WORK[w].name}</span></td><td className="r">{PAINTED.includes(w) ? "Painted" : w === "TouchUp" ? "Touch-up" : ""}</td></tr>)}
              </tbody></table>
            )}
          </div>
        </div>
      </div>
    </>
  );
}
