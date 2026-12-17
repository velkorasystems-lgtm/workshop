import { useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate, useParams } from "react-router-dom";
import { Camera, Check, Package, Play } from "lucide-react";
import { api } from "../api";
import type { JobDocuments, MyJob, StockRow } from "../types";
import { Crumbs, Field, Modal, Plate, WORK_SECTION, toast, useMe } from "../ui";
import { TaskList } from "./WorkOrder";
import { uploadFile } from "./Documents";

const STATUS_CHIP = { NotStarted: ["Waiting", "n"], InProgress: ["", "b"], Done: ["Done", "g"], QcPassed: ["Done", "g"] } as const;

export function MyJobsPage() {
  const me = useMe();
  const nav = useNavigate();
  const [tab, setTab] = useState<"today" | "done">("today");
  const jobs = useQuery({ queryKey: ["my-jobs"], queryFn: () => api.get<MyJob[]>("/api/my-jobs"), refetchInterval: 60_000 });
  const all = jobs.data ?? [];
  const today = all.filter((j) => j.status === "NotStarted" || j.status === "InProgress");
  const done = all.filter((j) => j.status === "Done" || j.status === "QcPassed");
  const list = tab === "today" ? today : done;
  return (
    <div className="phone">
      <div className="ph"><div><h1>My jobs</h1><p>{me.displayName}</p></div></div>
      <div className="seg full"><button className={tab === "today" ? "on" : ""} onClick={() => setTab("today")}>Today {today.length}</button>
        <button className={tab === "done" ? "on" : ""} onClick={() => setTab("done")}>Done {done.length}</button></div>
      {jobs.isLoading ? <div className="loading">Loading...</div> : null}
      {!jobs.isLoading && all.length === 0 ? <div className="panel empty">No jobs for you yet. If you expected some, ask the workshop manager to link your login to your name under Staff and payroll.</div> : null}
      {list.map((j) => {
        const chip = STATUS_CHIP[j.status];
        return (
          <button key={j.sectionId} className={`panel myjob ${j.status === "InProgress" ? "active" : ""}`} onClick={() => nav(`/my/${j.sectionId}`)}>
            <div className="row" style={{ justifyContent: "space-between" }}><Plate province={j.province} no={j.plateNo} />
              <span className={`chip c-${chip[1]}`}>{chip[0] || WORK_SECTION[j.section]}</span></div>
            <b className="mj-v">{j.vehicle}</b>
            <span className="muted">{j.others.length ? `Shared with ${j.others.map((o) => o.name.split(" ")[0]).join(", ")}, ${j.mySharePercent}%` : `${WORK_SECTION[j.section]}, ${j.subNo}`}</span>
            {j.tasks.length > 0 ? <>
              <div className="bar" style={{ margin: "10px 0 6px" }}><i style={{ width: `${j.progress}%` }} /></div>
              <div className="row muted" style={{ justifyContent: "space-between" }}><span>{j.tasks.filter((t) => t.done).length} of {j.tasks.length} lines done</span><b className="ink">{j.progress}%</b></div>
            </> : null}
          </button>
        );
      })}
    </div>
  );
}

export function MyJobPage() {
  const { sectionId } = useParams();
  const qc = useQueryClient();
  const jobs = useQuery({ queryKey: ["my-jobs"], queryFn: () => api.get<MyJob[]>("/api/my-jobs") });
  const j = jobs.data?.find((x) => x.sectionId === Number(sectionId));
  const docs = useQuery({ queryKey: ["documents", j?.jobId], queryFn: () => api.get<JobDocuments>(`/api/jobs/${j!.jobId}/documents`), enabled: !!j });
  const file = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [asking, setAsking] = useState(false);
  const move = useMutation({
    mutationFn: (status: "InProgress" | "Done") => api.post(`/api/work-sections/${j!.sectionId}/status`, { version: j!.version, status }),
    onSuccess: (_, status) => { qc.invalidateQueries({ queryKey: ["my-jobs"] }); toast("g", status === "Done" ? `${WORK_SECTION[j!.section]} marked done.` : `${WORK_SECTION[j!.section]} started.`); },
    onError: (e) => toast("r", (e as Error).message),
  });
  if (jobs.isLoading) return <div className="loading">Loading...</div>;
  if (!j) return <div className="phone"><Crumbs items={[["My jobs", "/my"]]} /><div className="panel empty">This job is no longer on your list.</div></div>;
  const photoType = docs.data?.checklist.find((c) => c.name.toLowerCase() === "photos")?.documentTypeId;
  const photos = docs.data?.documents.filter((d) => d.documentTypeId === photoType && d.onServer && d.contentType.startsWith("image/")) ?? [];
  const add = async (files: FileList | null) => {
    if (!files?.length || !photoType) return;
    setBusy(true);
    for (const f of Array.from(files)) {
      const err = await uploadFile(j.jobId, photoType, f);
      if (err) toast("r", err);
    }
    setBusy(false);
    qc.invalidateQueries({ queryKey: ["documents", j.jobId] });
  };
  return (
    <div className="phone">
      <Crumbs items={[["My jobs", "/my"], [`${j.plateNo}, ${WORK_SECTION[j.section].toLowerCase()}`]]} />
      <div className="row" style={{ justifyContent: "space-between" }}><Plate province={j.province} no={j.plateNo} size="xl" /><span className="chip c-k">-{j.subNo.split("-").pop()}</span></div>
      <div className="muted">{j.vehicle}, {WORK_SECTION[j.section].toLowerCase()}</div>
      <h3>Work to do</h3>
      <TaskList s={{ id: j.sectionId, tasks: j.tasks, status: j.status }} jobId={j.jobId} big />
      {j.notes ? <div className="note b">{j.notes}</div> : null}
      <h3>Photos</h3>
      {photos.length ? <div className="photos">{photos.slice(-6).map((p) => <img key={p.id} src={`/api/documents/${p.id}/file`} alt={p.fileName} />)}</div> : <div className="muted">No photos yet.</div>}
      <input ref={file} type="file" accept="image/*" capture="environment" multiple hidden onChange={(e) => { add(e.target.files); e.target.value = ""; }} />
      <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 10 }}>
        <button className="btn big" disabled={busy || !photoType} onClick={() => file.current?.click()}><Camera size={19} />{busy ? "Sending..." : "Add photo"}</button>
        <button className="btn big" disabled={j.status === "Done" || j.status === "QcPassed"} onClick={() => setAsking(true)}><Package size={19} />Ask material</button>
      </div>
      {asking ? <AskMaterial job={j} onClose={() => setAsking(false)} /> : null}
      {j.status === "NotStarted" ? <button className="btn pri big" disabled={move.isPending} onClick={() => move.mutate("InProgress")}><Play size={18} />Start {WORK_SECTION[j.section].toLowerCase()}</button> : null}
      {j.status === "InProgress" ? <button className="btn pri big" disabled={move.isPending} onClick={() => move.mutate("Done")}><Check size={19} />Mark {WORK_SECTION[j.section].toLowerCase()} done</button> : null}
      {j.status === "Done" || j.status === "QcPassed" ? <div className="note g">Done. The workshop manager can reopen it if something more is needed.</div> : null}
    </div>
  );
}

function AskMaterial({ job, onClose }: { job: MyJob; onClose: () => void }) {
  const items = useQuery({ queryKey: ["stock-items"], queryFn: () => api.get<StockRow[]>("/api/stock-items") });
  const [itemId, setItemId] = useState("");
  const [qty, setQty] = useState("");
  const [extra, setExtra] = useState(false);
  const [reason, setReason] = useState("");
  const m = useMutation({
    mutationFn: () => api.post("/api/material-requests", { jobId: job.jobId, section: job.section, itemId: Number(itemId), quantity: Number(qty), extra, reason, employeeId: null }),
    onSuccess: () => { toast("g", extra ? "Asked. The workshop manager approves extras before the stores issue them." : "Asked. The stores will issue it."); onClose(); },
    onError: (e) => toast("r", (e as Error).message),
  });
  const item = items.data?.find((i) => String(i.id) === itemId);
  return (
    <Modal title={`Material for ${job.plateNo}`} onClose={onClose} width={420}>
      <div style={{ display: "grid", gap: 12 }}>
        <Field label="Item"><select className="inp" value={itemId} onChange={(e) => setItemId(e.target.value)}><option value="">Choose</option>
          {items.data?.filter((i) => i.isActive && i.category !== "Paint").map((i) => <option key={i.id} value={i.id}>{i.name}</option>)}</select></Field>
        <Field label={`Quantity${item ? ` (${item.unit})` : ""}`}><input className="inp" inputMode="decimal" value={qty} onChange={(e) => setQty(e.target.value.replace(/[^0-9.]/g, ""))} /></Field>
        <label className="row" style={{ gap: 8 }}><input type="checkbox" checked={extra} onChange={(e) => setExtra(e.target.checked)} />This is extra, above the usual amount</label>
        <Field label={extra ? "Why is the extra needed?" : "Note"}><input className="inp" value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
        <button className="btn pri big" disabled={!itemId || !Number(qty) || (extra && !reason.trim()) || m.isPending} onClick={() => m.mutate()}>Ask the stores</button>
      </div>
    </Modal>
  );
}
