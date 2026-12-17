import { todayIso } from "./ui";

export type DateRange = { from: string; to: string };
export type RangeKey = "" | "today" | "week" | "month" | "range";

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;

/** The days a quick choice covers, by the garage's own calendar. The week starts on Monday. */
export function rangeOf(key: RangeKey, custom: DateRange): DateRange {
  const today = todayIso();
  const d = new Date(`${today}T00:00:00`);
  if (key === "today") return { from: today, to: today };
  if (key === "week") { const back = (d.getDay() + 6) % 7; const s = new Date(d); s.setDate(d.getDate() - back); return { from: iso(s), to: today }; }
  if (key === "month") return { from: iso(new Date(d.getFullYear(), d.getMonth(), 1)), to: today };
  if (key === "range") return custom;
  return { from: "", to: "" };
}

const LABELS: [RangeKey, string][] = [["", "All time"], ["today", "Today"], ["week", "This week"], ["month", "This month"], ["range", "Date range"]];

/** Quick date choices with a custom range. Used on the job cards list and the home page. */
export function DateFilter({ value, custom, onChange, allLabel = "All time" }: {
  value: RangeKey; custom: DateRange; onChange: (key: RangeKey, custom: DateRange) => void; allLabel?: string;
}) {
  return (
    <div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
      <div className="seg" role="group" aria-label="Dates">
        {LABELS.map(([k, label]) => <button key={k} className={value === k ? "on" : ""} onClick={() => onChange(k, custom)}>{k === "" ? allLabel : label}</button>)}
      </div>
      {value === "range" ? <>
        <input className="inp" type="date" aria-label="From" style={{ width: 150 }} value={custom.from} max={custom.to || todayIso()} onChange={(e) => onChange("range", { ...custom, from: e.target.value })} />
        <span className="muted">to</span>
        <input className="inp" type="date" aria-label="To" style={{ width: 150 }} value={custom.to} min={custom.from} max={todayIso()} onChange={(e) => onChange("range", { ...custom, to: e.target.value })} />
      </> : null}
    </div>
  );
}
