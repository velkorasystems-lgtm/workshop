import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { useNavigate } from "react-router-dom";
import { Clock, Hourglass, UserRound, Users } from "lucide-react";
import { api } from "../api";
import type { BoardCard, Employee, Person, Stage } from "../types";
import { Crumbs, Plate, Team, daysText } from "../ui";

const COLUMNS: { key: string; name: string; dot: string; stages: Stage[] }[] = [
  { key: "assessor", name: "With assessor", dot: "#D2574E", stages: ["WithAssessor"] },
  { key: "nowo", name: "No work order", dot: "#A3ABB3", stages: ["NoWorkOrder"] },
  { key: "parts", name: "Parts", dot: "#DB9A2B", stages: ["Parts"] },
  { key: "dent", name: "Denting", dot: "#4A7DC0", stages: ["Denting"] },
  { key: "paint", name: "Painting", dot: "#7A5CC0", stages: ["Painting"] },
  { key: "mech", name: "Mechanical", dot: "#2F8F9D", stages: ["Mechanical"] },
  { key: "ready", name: "Ready", dot: "#7FB83A", stages: ["WaitingQc", "Ready"] },
];

type Kind = "All" | "Insurance" | "Personal" | "Mechanical";
const cats = (c: BoardCard) => (c.categories && c.categories !== "None" ? c.categories.split(", ") : [c.jobType]);

export function BoardPage() {
  const nav = useNavigate();
  const [kind, setKind] = useState<Kind>("All");
  const [worker, setWorker] = useState("");
  const [advisor, setAdvisor] = useState("");
  const [overdue, setOverdue] = useState(false);
  const board = useQuery({ queryKey: ["board"], queryFn: () => api.get<BoardCard[]>("/api/board"), refetchInterval: 60_000 });
  const staff = useQuery({ queryKey: ["employees"], queryFn: () => api.get<Employee[]>("/api/employees") });
  const people = useQuery({ queryKey: ["people"], queryFn: () => api.get<Person[]>("/api/people") });
  const all = board.data ?? [];
  const cards = all.filter((c) => (kind === "All" || cats(c).includes(kind))
    && (!worker || (c.workers ?? c.team.map((t) => t.employeeId)).includes(Number(worker)))
    && (!advisor || c.advisorId === Number(advisor))
    && (!overdue || c.overdue));
  const cols = COLUMNS.filter((c) => c.key !== "nowo" || cards.some((x) => x.stage === "NoWorkOrder"));
  const late = all.filter((c) => c.overdue).length;
  const advisorName = (id: number | null) => people.data?.find((p) => p.id === id)?.name;

  return (
    <div className="boardpage">
      <div className="ph">
        <div><Crumbs items={[["Home", "/"], ["Workshop"]]} /><h1>Workshop</h1><p>Every vehicle in the garage, by the stage it is really at. Open a card to update it.</p></div>
      </div>
      <div className="boardbar">
        <div className="seg" role="group" aria-label="Kind of work">{(["All", "Insurance", "Personal", "Mechanical"] as const).map((t) => (
          <button key={t} className={kind === t ? "on" : ""} onClick={() => setKind(t)}>{t}<em>{t === "All" ? all.length : all.filter((c) => cats(c).includes(t)).length}</em></button>))}</div>
        <label className="selectbox"><Users size={17} />
          <select value={worker} onChange={(e) => setWorker(e.target.value)} aria-label="Technician">
            <option value="">All technicians</option>
            {staff.data?.filter((e) => e.isActive).map((e) => <option key={e.id} value={e.id}>{e.name}</option>)}
          </select></label>
        <label className="selectbox"><UserRound size={17} />
          <select value={advisor} onChange={(e) => setAdvisor(e.target.value)} aria-label="Service advisor">
            <option value="">All service advisors</option>
            {people.data?.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select></label>
        <button className={`btn sm ${overdue ? "pri" : ""}`} aria-pressed={overdue} onClick={() => setOverdue(!overdue)}><Clock size={15} />Past promised date{late ? ` (${late})` : ""}</button>
        <span className="muted sm" style={{ marginLeft: "auto" }}>{cards.length} of {all.length} vehicles</span>
      </div>
      {board.isLoading ? <div className="loading">Loading...</div> : null}
      <div className="kanban" style={{ gridTemplateColumns: cols.map((col) => cards.some((c) => col.stages.includes(c.stage)) ? "minmax(206px, 1fr)" : "minmax(128px, 0.55fr)").join(" ") }}>
        {cols.map((col) => {
          const here = cards.filter((c) => col.stages.includes(c.stage));
          return (
            <section key={col.key} className="kcol" aria-label={col.name}>
              <div className="khd"><i style={{ background: col.dot }} /><b>{col.name}</b><span>{here.length}</span></div>
              <div className="kcards">
                {here.length === 0 ? <div className="kempty">None</div> : here.map((c) => {
                  const slow = (c.stage === "WithAssessor" && c.days > 2) || (["Denting", "Painting", "Mechanical"].includes(c.stage) && c.days > 3);
                  const kinds = cats(c);
                  return (
                    <button key={c.jobId} className={`kcard ${slow || c.overdue ? "late" : ""}`} onClick={() => nav(`/jobs/${c.jobId}`)}>
                      <div className="kc-top"><Plate province={c.province} no={c.plateNo} />
                        <span className="kinds">{kinds.map((k) => <i key={k} className={`k-${k.toLowerCase()}`} title={k}>{k[0]}</i>)}</span></div>
                      <div className="kc-mid"><b>{c.vehicle}</b><span>{c.insurer ?? (kinds.includes("Mechanical") && kinds.length === 1 ? "Service" : "Personal")}</span></div>
                      {c.progress > 0 && c.stage !== "Ready" ? <div className="kbar" aria-label={`${c.progress}% done`}><i style={{ width: `${c.progress}%` }} /></div> : null}
                      <div className="kc-foot">
                        {c.team.length ? <Team people={c.team} size={24} /> : <span className="muted sm">{advisorName(c.advisorId) ?? "Unassigned"}</span>}
                        <span className="kc-tags">
                          {c.workBeforeApproval ? <span className="chip c-a" title="Working before approval"><Hourglass size={12} /></span> : null}
                          {c.stage === "Ready" ? <span className="chip c-g">Ready</span>
                            : c.overdue ? <span className="chip c-r"><Clock size={12} />Was due {new Date(c.promisedOn + "T00:00").toLocaleDateString("en-GB", { day: "numeric", month: "short" })}</span>
                            : c.promisedOn ? <span className={`chip ${slow ? "c-r" : "c-n"}`}><Clock size={12} />Due {new Date(c.promisedOn + "T00:00").toLocaleDateString("en-GB", { day: "numeric", month: "short" })}</span>
                            : <span className={`chip ${slow ? "c-r" : c.days >= 2 ? "c-a" : "c-n"}`}><Clock size={12} />{daysText(c.days)}</span>}
                        </span>
                      </div>
                    </button>
                  );
                })}
              </div>
            </section>
          );
        })}
      </div>
    </div>
  );
}
