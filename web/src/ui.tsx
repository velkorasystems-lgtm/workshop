import { createContext, useContext, useEffect, useState, type ReactNode } from "react";
import { useNavigate } from "react-router-dom";
import { ArrowLeft, ChevronRight } from "lucide-react";
import { Link } from "react-router-dom";
import type { AssessorCode, BodyType, JobStatus, JobType, Me, PanelWork, Role, Section, Stage, Trade, WorkSection, SectionStatus } from "./types";

export const MeContext = createContext<Me | null>(null);
export function useMe(): Me {
  const me = useContext(MeContext);
  if (!me) throw new Error("Not signed in");
  return me;
}
export const can = (me: Me, permission: string) => me.permissions.includes(permission);

const money = new Intl.NumberFormat("en-LK", { minimumFractionDigits: 0, maximumFractionDigits: 2 });
const money2 = new Intl.NumberFormat("en-LK", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
/** Whole rupees without decimals (42,200); any amount with cents always with two places (42,377.30). */
export const fmt = (n: number | null | undefined) => (n == null ? "" : Number.isInteger(Math.round(n * 100) / 100) ? money.format(n) : money2.format(n));
export const fmt2 = (n: number | null | undefined) => (n == null ? "" : money2.format(n));

export function fmtDate(iso: string | null | undefined) {
  if (!iso) return "";
  const d = iso.length === 10 ? new Date(iso + "T00:00:00") : new Date(iso);
  return d.toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: iso.length === 10 ? undefined : "Asia/Colombo" });
}
export function fmtDateTime(iso: string | null | undefined) {
  if (!iso) return "";
  return new Date(iso).toLocaleString("en-GB", { day: "numeric", month: "short", hour: "numeric", minute: "2-digit", timeZone: "Asia/Colombo" });
}
export function todayIso() {
  const now = new Date(Date.now() + 5.5 * 3600 * 1000);
  return now.toISOString().slice(0, 10);
}

export function Plate({ province, no, size }: { province?: string; no: string; size?: "lg" | "xl" }) {
  return (
    <span className={`plate ${size ?? ""}`}>
      {province ? <i>{province}</i> : null}
      {no}
    </span>
  );
}

const AV = ["#3F7A1F", "#2F5F98", "#9A5B13", "#7A3E8E", "#B2453B", "#1F7A73", "#5B6470", "#8B6B12"];
export function Avatar({ name, size = 28 }: { name: string; size?: number }) {
  const initials = name.split(" ").filter(Boolean).slice(0, 2).map((p) => p[0]).join("").toUpperCase();
  const c = AV[[...name].reduce((a, ch) => a + ch.charCodeAt(0), 0) % AV.length];
  return <span className="av" style={{ width: size, height: size, background: c, fontSize: Math.round(size * 0.38) }}>{initials}</span>;
}

export function Chip({ kind = "n", children }: { kind?: "g" | "a" | "r" | "b" | "n" | "k"; children: ReactNode }) {
  return <span className={`chip c-${kind}`}>{children}</span>;
}

export const STATUS: Record<JobStatus, [string, "g" | "a" | "r" | "b" | "n"]> = {
  Open: ["Open", "a"], InWorkshop: ["In workshop", "b"], Completed: ["Completed", "g"], Closed: ["Closed", "n"], Cancelled: ["Cancelled", "r"],
};
export const JOB_TYPE: Record<JobType, string> = { Insurance: "Insurance", Personal: "Personal", Mechanical: "Mechanical", Repaint: "Repaint" };
export const SECTIONS: Section[] = ["Parts", "Misc", "RemoveRefit", "Repair", "Paint", "Mechanical"];
export const SECTION_NAME: Record<Section, string> = {
  Parts: "Spare parts", Misc: "Miscellaneous", RemoveRefit: "Remove and refit", Repair: "Repair", Paint: "Paint", Mechanical: "Mechanical",
};
export const BODY: Record<BodyType, string> = {
  Sedan: "Sedan", Hatchback: "Hatchback", Wagon: "Wagon", Suv: "SUV", Kei: "Kei car", Van: "Van", DoubleCab: "Double cab",
};
export const BODY_KEY: Record<BodyType, string> = {
  Sedan: "sedan", Hatchback: "hatchback", Wagon: "wagon", Suv: "suv", Kei: "kei", Van: "van", DoubleCab: "doublecab",
};
export const ROLE: Record<Role, string> = {
  Owner: "Owner", WorkshopManager: "Workshop manager", FrontDesk: "Front desk", Purchasing: "Purchasing",
  StoreKeeper: "Store keeper", Accounts: "Accounts", Technician: "Technician", ServiceAdvisor: "Service advisor", Admin: "System administrator",
};
/** The owner and the system administrator. */
export const isTop = (me: Me) => me.role === "Owner" || me.role === "Admin";
export const CODE: Record<AssessorCode, { short: string; name: string; kind: "a" | "b" | "n" | "r" | "g" }> = {
  Allowed: { short: "OK", name: "Approved", kind: "g" },
  NotApproved: { short: "NA", name: "Not approved", kind: "r" },
  DismantleReport: { short: "DR", name: "DR", kind: "a" },
  TestRun: { short: "TR", name: "TR, test run report", kind: "a" },
  UseSame: { short: "US", name: "Use same", kind: "n" },
  NotNecessary: { short: "NN", name: "Not necessary", kind: "n" },
  OwnersAccount: { short: "OA", name: "Owner's account", kind: "a" },
  Deleted: { short: "Deleted", name: "Deleted", kind: "r" },
  Grouped: { short: "Group", name: "In a group", kind: "b" },
  Ref: { short: "ref", name: "ref (included in a group)", kind: "b" },
};
// Bright, clearly different colours so each kind of work is seen at a glance on the car diagram and the printouts.
export const PANEL_WORK: Record<PanelWork, { name: string; fill: string; hatch?: boolean }> = {
  Replace: { name: "Replace", fill: "#FF3B30" },
  ReplacePaint: { name: "Replace and paint", fill: "#FF8A00" },
  DentPaint: { name: "Denting and paint", fill: "#1E88FF" },
  Paint: { name: "Paint", fill: "#22C55E" },
  TouchUp: { name: "Touch-up", fill: "#E91E8C" },
  RemoveRefit: { name: "Remove and refit", fill: "#FFD400" },
};

export function Note({ kind, children }: { kind: "a" | "g" | "r" | "b"; children: ReactNode }) {
  return <div className={`note ${kind}`}>{children}</div>;
}

/** Brief message in the corner after an action, so the user always knows whether it worked. */
let pushToast: ((t: { kind: "g" | "r"; text: string }) => void) | null = null;
export function toast(kind: "g" | "r", text: string) { pushToast?.({ kind, text }); }
export function Toasts() {
  const [t, setT] = useState<{ kind: "g" | "r"; text: string } | null>(null);
  useEffect(() => {
    pushToast = setT;
    return () => { pushToast = null; };
  }, []);
  useEffect(() => {
    if (!t) return;
    const id = setTimeout(() => setT(null), t.kind === "r" ? 7000 : 3000);
    return () => clearTimeout(id);
  }, [t]);
  if (!t) return null;
  return <div className={`toast note ${t.kind}`} role="status" onClick={() => setT(null)}>{t.text}</div>;
}

export function Field({ label, error, children }: { label: string; error?: string | null; children: ReactNode }) {
  return (
    <div className="field">
      <label>{label}</label>
      {children}
      {error ? <span className="ferr">{error}</span> : null}
    </div>
  );
}

/**
 * Breadcrumbs at the top left of every page except Home. The arrow goes back one level,
 * to the last crumb that has a link.
 */
export function Crumbs({ items }: { items: [string, string?][] }) {
  const nav = useNavigate();
  const parent = [...items].reverse().find(([, to]) => to)?.[1] ?? "/";
  return (
    <nav className="crumbs" aria-label="Breadcrumb">
      <button type="button" className="back" onClick={() => nav(parent)} aria-label="Back"><ArrowLeft size={16} /></button>
      {items.map(([label, to], i) => (
        <span key={i} className="row" style={{ gap: 6 }}>
          {i > 0 ? <ChevronRight size={14} className="sep" /> : null}
          {to ? <Link to={to}>{label}</Link> : <span>{label}</span>}
        </span>
      ))}
    </nav>
  );
}

export const STAGE: Record<Stage, [string, "g" | "a" | "r" | "b" | "n"]> = {
  NoWorkOrder: ["No work order", "n"], WithAssessor: ["With assessor", "r"], Parts: ["Parts", "a"], Denting: ["Denting", "b"],
  Painting: ["Painting", "b"], Mechanical: ["Mechanical", "b"], WaitingQc: ["Waiting QC", "n"], Ready: ["Ready", "g"],
};

export function daysText(days: number) {
  return days <= 0 ? "Today" : days === 1 ? "1 day" : `${days} days`;
}

export function Team({ people, size = 26 }: { people: { name: string }[]; size?: number }) {
  if (people.length === 0) return <span className="muted">Not assigned</span>;
  return <span className="avs">{people.map((p) => <span key={p.name} title={p.name}><Avatar name={p.name} size={size} /></span>)}</span>;
}

export const TRADE: Record<Trade, string> = {
  Tinker: "Tinker", Painter: "Painter", Mechanic: "Mechanic", Helper: "Helper", Office: "Office", Manager: "Manager",
};
export const WORK_SECTION: Record<WorkSection, string> = {
  Denting: "Denting", Painting: "Painting", SpareParts: "Spare parts", Mechanical: "Mechanical repair", Misc: "Miscellaneous",
};
export const SECTION_STATUS: Record<SectionStatus, [string, "g" | "a" | "b" | "n"]> = {
  NotStarted: ["Not started", "n"], InProgress: ["In progress", "b"], Done: ["Done", "g"], QcPassed: ["Done", "g"],
};

/** Simple dialog over the page. Closes on Escape or the backdrop. */
export function Modal({ title, onClose, children, width = 560 }: { title: string; onClose: () => void; children: ReactNode; width?: number }) {
  useEffect(() => {
    const k = (e: KeyboardEvent) => { if (e.key === "Escape") onClose(); };
    window.addEventListener("keydown", k);
    return () => window.removeEventListener("keydown", k);
  }, [onClose]);
  return (
    <div className="backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className="modal" role="dialog" aria-modal="true" aria-label={title} style={{ width }}>
        <div className="hd"><h3>{title}</h3><button className="btn sm" onClick={onClose}>Close</button></div>
        <div className="body">{children}</div>
      </div>
    </div>
  );
}

/** One CSV writer for every export. Every cell is quoted, and a cell that a spreadsheet would read as a formula gets a leading apostrophe. */
export function csvCell(v: unknown) {
  let s = v == null ? "" : String(v);
  if (/^[=+\-@\t\r]/.test(s)) s = "'" + s;
  return `"${s.replace(/"/g, '""')}"`;
}
export function downloadCsv(fileName: string, header: string[], rows: unknown[][]) {
  const text = [header, ...rows].map((r) => r.map(csvCell).join(",")).join("\r\n");
  const url = URL.createObjectURL(new Blob(["﻿" + text], { type: "text/csv;charset=utf-8" }));
  const a = document.createElement("a"); a.href = url; a.download = fileName; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** How an estimate is named on screens: the main estimate, a supplementary, or work the customer pays for himself. */
export const estimateName = (x: { label: string; paidByCustomer?: boolean; isClaim?: boolean; claimNo?: string }) =>
  x.label === "Main" ? "Main estimate" : x.paidByCustomer ? `Customer's own work ${x.label}` : x.isClaim ? `Claim ${x.label}${x.claimNo ? ` (${x.claimNo})` : ""}` : /^DR\d*$/.test(x.label) ? `DR supplementary${x.label.length > 2 ? ` ${x.label.slice(2)}` : ""}` : `Supplementary ${x.label}`;

/** The insurance claims on a job: the main estimate of an insurance job, plus every further claim added later. */
export type ClaimRef = { estimateId: number; label: string; insurer: string; claimNo: string };
export function jobClaims(
  j: { jobType: string; claimNo: string; insurer: { name: string } | null; estimates: { id: number; label: string; isClaim: boolean; insurerId: number | null; claimNo: string }[] },
  insurers?: { id: number; name: string }[],
): ClaimRef[] {
  const out: ClaimRef[] = [];
  const main = j.estimates.find((e) => e.label === "Main");
  if (j.jobType === "Insurance" && main) out.push({ estimateId: main.id, label: "Main claim", insurer: j.insurer?.name ?? "", claimNo: j.claimNo });
  for (const e of j.estimates.filter((x) => x.isClaim))
    out.push({ estimateId: e.id, label: `Claim ${e.label}`, insurer: insurers?.find((i) => i.id === e.insurerId)?.name ?? "Insurer", claimNo: e.claimNo });
  return out;
}

/** A bill's colour: each claim in order, then the customer's own work. The same everywhere on the job. */
export function billClass(name: string) {
  if (name === "Customer") return "bc";
  const n = Number(name.replace(/^Claim\s*/, "")) || 1;
  return `b${(n - 1) % 3}`;
}
export function BillTag({ name }: { name: string }) {
  return <span className={`bt ${billClass(name)}`}>{name === "Customer" ? "Customer" : name}</span>;
}
/** Panels with halves: 2, 2.5. */
export const fmtPanels = (n: number) => (Number.isInteger(n) ? String(n) : n.toFixed(1));
