import { useEffect, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Camera, CheckCircle2, CircleAlert, FileText, HardDrive, RefreshCw, Upload } from "lucide-react";
import { api, ApiError } from "../api";
import type { JobDocuments } from "../types";
import { Chip, Modal, can, fmtDateTime, toast, useMe } from "../ui";

/** Sends one file. Returns an error message, or null when it was attached. */
export async function uploadFile(jobId: number, typeId: number | string, file: File, extra?: { revisionId?: number; replacesId?: number }): Promise<string | null> {
  return (await uploadDocument(jobId, typeId, file, extra)).error;
}

/** Uploads a document and gives back its id, or the reason it was refused. */
export async function uploadDocument(jobId: number, typeId: number | string, file: File, extra?: { revisionId?: number; replacesId?: number }): Promise<{ id: number | null; error: string | null }> {
  const blob = await prepare(file);
  const name = blob === file ? file.name : file.name.replace(/\.[^.]+$/, "") + ".jpg";
  const form = new FormData();
  form.append("file", blob, name);
  form.append("documentTypeId", String(typeId));
  if (extra?.revisionId) form.append("revisionId", String(extra.revisionId));
  if (extra?.replacesId) form.append("replacesId", String(extra.replacesId));
  const res = await fetch(`/api/jobs/${jobId}/documents`, { method: "POST", body: form, headers: { "X-Velkora-Request": "1" }, credentials: "same-origin" });
  if (res.ok) { const body = await res.json().catch(() => null); return { id: body?.id ?? null, error: null }; }
  const body = await res.json().catch(() => null);
  return { id: null, error: body?.error?.message ?? "upload failed" };
}

/** Shrinks phone photos before upload so they stay readable but small. PDFs go as they are. */
export async function prepare(file: File): Promise<Blob> {
  if (!file.type.startsWith("image/") || file.size < 1_200_000) return file;
  try {
    const bmp = await createImageBitmap(file);
    const scale = Math.min(1, 2000 / Math.max(bmp.width, bmp.height));
    const canvas = document.createElement("canvas");
    canvas.width = Math.round(bmp.width * scale);
    canvas.height = Math.round(bmp.height * scale);
    canvas.getContext("2d")!.drawImage(bmp, 0, 0, canvas.width, canvas.height);
    const blob = await new Promise<Blob | null>((r) => canvas.toBlob(r, "image/jpeg", 0.82));
    return blob ?? file;
  } catch {
    return file;
  }
}

type Doc = JobDocuments["documents"][number];

/** Shows a photo or PDF inside the app. The file is fetched once and shown from memory, so nothing opens in a new tab. */
function DocViewer({ doc, onClose }: { doc: Doc; onClose: () => void }) {
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let made: string | null = null;
    fetch(`/api/documents/${doc.id}/file`, { credentials: "same-origin" })
      .then((r) => (r.ok ? r.blob() : Promise.reject()))
      .then((b) => { made = URL.createObjectURL(b); setUrl(made); })
      .catch(() => setFailed(true));
    return () => { if (made) URL.revokeObjectURL(made); };
  }, [doc.id]);
  const pdf = /\.pdf$/i.test(doc.fileName);
  return (
    <Modal title={doc.fileName} onClose={onClose} width={980}>
      <div style={{ display: "grid", gap: 12 }}>
        {failed ? <div className="note r">The file could not be opened. It may have been removed.</div>
          : !url ? <div className="loading">Opening...</div>
          : pdf ? <iframe title={doc.fileName} src={url} style={{ width: "100%", height: "72vh", border: "1px solid var(--line)", borderRadius: 10 }} />
          : <img src={url} alt={doc.fileName} style={{ maxWidth: "100%", maxHeight: "72vh", objectFit: "contain", justifySelf: "center", borderRadius: 10 }} />}
        <div className="row"><span className="muted">{doc.documentType}, {doc.uploadedBy}, {fmtDateTime(doc.uploadedAt)}</span><span style={{ flex: 1 }} />
          {url ? <a className="btn" href={url} download={doc.fileName}>Download</a> : null}
          <button className="btn pri" onClick={onClose}>Close</button></div>
      </div>
    </Modal>
  );
}

/**
 * Takes a photo with a camera: the stand webcam over the desk for scanning papers, or the phone or tablet camera.
 * Each shot is checked before it is saved, and "Save and take another" keeps the camera on for multi page papers.
 */
export function CameraCapture({ title, onSave, onClose }: { title: string; onSave: (file: File) => Promise<boolean>; onClose: () => void }) {
  const video = useRef<HTMLVideoElement>(null);
  const [stream, setStream] = useState<MediaStream | null>(null);
  const [devices, setDevices] = useState<MediaDeviceInfo[]>([]);
  const [deviceId, setDeviceId] = useState(() => { try { return localStorage.getItem("vw-camera") ?? ""; } catch { return ""; } });
  const [shot, setShot] = useState<{ blob: Blob; url: string } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saved, setSaved] = useState(0);

  useEffect(() => {
    if (!navigator.mediaDevices?.getUserMedia) { setError("This browser can't use a camera here. Use Attach files instead."); return; }
    let live: MediaStream | null = null;
    let stopped = false;
    navigator.mediaDevices.getUserMedia({
      video: deviceId ? { deviceId: { exact: deviceId }, width: { ideal: 2560 }, height: { ideal: 1440 } } : { facingMode: "environment", width: { ideal: 2560 }, height: { ideal: 1440 } },
      audio: false,
    }).then(async (s) => {
      if (stopped) { s.getTracks().forEach((t) => t.stop()); return; }
      live = s; setStream(s); setError(null);
      const all = await navigator.mediaDevices.enumerateDevices();
      setDevices(all.filter((d) => d.kind === "videoinput"));
    }).catch((e: Error) => setError(e.name === "NotAllowedError" ? "Camera access was refused. Allow the camera for this site in the browser, or use Attach files."
      : e.name === "NotFoundError" || e.name === "OverconstrainedError" ? "No camera was found. Plug in the camera, or use Attach files." : "The camera could not be started. Use Attach files instead."));
    return () => { stopped = true; live?.getTracks().forEach((t) => t.stop()); };
  }, [deviceId]);
  useEffect(() => { if (video.current && stream) video.current.srcObject = stream; }, [stream, shot]);
  useEffect(() => () => { if (shot) URL.revokeObjectURL(shot.url); }, [shot]);

  const take = async () => {
    const v = video.current;
    if (!v || !v.videoWidth) return;
    const canvas = document.createElement("canvas");
    canvas.width = v.videoWidth; canvas.height = v.videoHeight;
    canvas.getContext("2d")!.drawImage(v, 0, 0);
    const blob = await new Promise<Blob | null>((r) => canvas.toBlob(r, "image/jpeg", 0.88));
    if (blob) setShot({ blob, url: URL.createObjectURL(blob) });
  };
  const save = async (another: boolean) => {
    if (!shot) return;
    setSaving(true);
    const stamp = new Date().toISOString().slice(0, 19).replace(/[-:T]/g, "");
    const ok = await onSave(new File([shot.blob], `scan-${stamp}.jpg`, { type: "image/jpeg" }));
    setSaving(false);
    if (!ok) return;
    setSaved(saved + 1);
    setShot(null);
    if (!another) onClose();
  };
  return (
    <Modal title={title} onClose={onClose} width={900}>
      <div style={{ display: "grid", gap: 12 }}>
        {error ? <div className="note r">{error}</div> : null}
        {devices.length > 1 ? (
          <select className="inp" value={deviceId} aria-label="Camera" onChange={(e) => { setDeviceId(e.target.value); try { localStorage.setItem("vw-camera", e.target.value); } catch { /* not kept */ } }}>
            <option value="">Default camera</option>
            {devices.map((d, i) => <option key={d.deviceId} value={d.deviceId}>{d.label || `Camera ${i + 1}`}</option>)}
          </select>
        ) : null}
        <div className="camview">
          {shot ? <img src={shot.url} alt="Photo just taken" /> : <video ref={video} autoPlay playsInline muted />}
        </div>
        <div className="row">
          <span className="muted">{saved ? `${saved} saved. ` : ""}{shot ? "Check that the page is clear and straight." : "Place the paper under the camera, then take the photo."}</span>
          <span style={{ flex: 1 }} />
          {shot ? <>
            <button className="btn" disabled={saving} onClick={() => setShot(null)}><RefreshCw size={16} />Retake</button>
            <button className="btn" disabled={saving} onClick={() => save(true)}>Save and take another</button>
            <button className="btn pri" disabled={saving} onClick={() => save(false)}>{saving ? "Saving..." : "Save"}</button>
          </> : <>
            <button className="btn" onClick={onClose}>{saved ? "Done" : "Cancel"}</button>
            <button className="btn pri" disabled={!stream} onClick={take}><Camera size={16} />Take photo</button>
          </>}
        </div>
      </div>
    </Modal>
  );
}

export function DocumentsPanel({ jobId, focusTypeId, title = "Documents" }: { jobId: number; focusTypeId?: number; title?: string }) {
  const me = useMe();
  const qc = useQueryClient();
  const docs = useQuery({ queryKey: ["documents", jobId], queryFn: () => api.get<JobDocuments>(`/api/jobs/${jobId}/documents`) });
  const [typeId, setTypeId] = useState(focusTypeId ? String(focusTypeId) : "");
  const [busy, setBusy] = useState(false);
  const [camera, setCamera] = useState(false);
  const [history, setHistory] = useState(false);
  const replaceInput = useRef<HTMLInputElement>(null);
  const [replacing, setReplacing] = useState<Doc | null>(null);
  const replace = async (file: File) => {
    if (!replacing) return;
    setBusy(true);
    const error = await uploadFile(jobId, replacing.documentTypeId, file, { replacesId: replacing.id });
    setBusy(false);
    setReplacing(null);
    if (error) { toast("r", error); return; }
    toast("g", `${replacing.fileName} replaced. The earlier copy is kept in the history.`);
    qc.invalidateQueries({ queryKey: ["documents", jobId] });
  };
  const [viewing, setViewing] = useState<Doc | null>(null);
  const isImage = (x: { contentType: string }) => /^image\//.test(x.contentType);
  // Replace and remove, for the current copy of a file, for those allowed.
  const actions = (x: Doc, cls: string) =>
    !x.replacedAt && (can(me, "JobsEdit") || can(me, "DocumentsDelete")) ? <div className={cls === "acts" ? "acts" : "row"} style={cls === "acts" ? undefined : { gap: 6 }}>
      {can(me, "JobsEdit") ? <button className="btn sm" disabled={busy} onClick={() => { setReplacing(x); replaceInput.current?.click(); }}>Replace</button> : null}
      {can(me, "DocumentsDelete") ? <button className="btn sm ghost danger" aria-label={`Remove ${x.fileName}`} onClick={() => {
        const reason = prompt(`Remove ${x.fileName}? Type the reason:`);
        if (reason?.trim()) del.mutate({ id: x.id, reason });
      }}>Remove</button> : null}
    </div> : null;
  const input = useRef<HTMLInputElement>(null);

  const upload = async (files: FileList) => {
    if (!typeId) { toast("r", "Choose what kind of document this is first."); return; }
    setBusy(true);
    let ok = 0;
    for (const file of Array.from(files)) {
      const error = await uploadFile(jobId, typeId, file);
      if (error) toast("r", `${file.name}: ${error}`);
      else ok++;
    }
    setBusy(false);
    if (ok) toast("g", `${ok} file${ok > 1 ? "s" : ""} attached.`);
    qc.invalidateQueries({ queryKey: ["documents", jobId] });
    qc.invalidateQueries({ queryKey: ["job", String(jobId)] });
  };

  const del = useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string }) => api.post(`/api/documents/${id}/delete`, { reason }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["documents", jobId] }); toast("g", "Document removed."); },
    onError: (e) => toast("r", (e as ApiError).message),
  });

  const d = docs.data;
  return (
    <div className="panel">
      <div className="hd"><h3>{title}</h3><div className="r">{d ? (d.missingRequired > 0 ? <Chip kind="a">{d.missingRequired} required missing</Chip> : <Chip kind="g">All required attached</Chip>) : null}</div></div>
      {d ? (
        <div style={{ padding: "12px 18px", display: "flex", flexWrap: "wrap", gap: 8, borderBottom: "1px solid var(--line2)" }}>
          {d.checklist.map((c) => (
            <span key={c.documentTypeId} className={`chip c-${c.count > 0 ? "g" : c.required ? "a" : "n"}`}>
              {c.count > 0 ? <CheckCircle2 size={13} /> : c.required ? <CircleAlert size={13} /> : null}{c.name}{c.count > 1 ? ` (${c.count})` : ""}
            </span>
          ))}
        </div>
      ) : null}
      <div className="row" style={{ padding: "12px 18px", flexWrap: "wrap" }}>
        <select className="cell-in" style={{ width: 220 }} value={typeId} onChange={(e) => setTypeId(e.target.value)} aria-label="Document type">
          <option value="">What is it?</option>
          {d?.checklist.map((c) => <option key={c.documentTypeId} value={c.documentTypeId}>{c.name}</option>)}
        </select>
        <button className="btn sm pri" disabled={busy || !typeId} onClick={() => input.current?.click()}><Upload size={15} />{busy ? "Uploading..." : "Attach files"}</button>
        <button className="btn sm" disabled={busy || !typeId} onClick={() => setCamera(true)}><Camera size={15} />Take photo</button>
        <input ref={input} type="file" hidden multiple accept="application/pdf,image/jpeg,image/png,image/webp" onChange={(e) => { if (e.target.files?.length) upload(e.target.files); e.target.value = ""; }} />
        <span className="muted" style={{ fontSize: 12.5 }}>PDF, JPEG, PNG or WEBP, up to 15 MB each</span>
      </div>
      {d && d.documents.length > 0 ? (
        <div className="doctiles">
          {d.checklist.map((c) => {
            const mine = d.documents.filter((x) => x.documentTypeId === c.documentTypeId && (history || !x.replacedAt));
            if (mine.length === 0) return null;
            return (
              <div key={c.documentTypeId}>
                <div className="doctype">{c.name} <span className="muted">{mine.length}</span></div>
                {mine.some((x) => isImage(x)) ? <div className="tilegrid">{mine.filter((x) => isImage(x)).map((x) => (
                  <div key={x.id} className={`doctile ${x.replacedAt ? "old" : ""}`}>
                    <button type="button" className="dthumb" disabled={!x.onServer} onClick={() => setViewing(x)} aria-label={`Open ${x.fileName}`}>
                      {!x.onServer ? <span className="tph"><HardDrive size={26} /><span>On the office PC</span></span> : <img src={`/api/documents/${x.id}/file`} alt="" loading="lazy" />}
                    </button>
                    <div className="meta">
                      <b title={x.fileName}>{x.fileName}</b>
                      <span>{fmtDateTime(x.uploadedAt)}, {x.uploadedBy}</span>
                      {x.replacedAt ? <span>Replaced {fmtDateTime(x.replacedAt)}</span> : x.replacesId ? <span className="new">New copy</span> : null}
                      {x.onServer ? <span>{x.pcCopiedAt ? "Copied to the office PC" : "Not on the office PC yet"}</span> : null}
                    </div>
                    {actions(x, "acts")}
                  </div>
                ))}</div> : null}
                {mine.some((x) => !isImage(x)) ? <div className="doclines">{mine.filter((x) => !isImage(x)).map((x) => (
                  <div key={x.id} className={`docline ${x.replacedAt ? "old" : ""}`}>
                    <FileText size={20} />
                    <div style={{ flex: 1, minWidth: 0 }}>
                      {x.onServer ? <button type="button" className="linkbtn" onClick={() => setViewing(x)}><b>{x.fileName}</b></button> : <b>{x.fileName}</b>}
                      <div className="muted sm">{fmtDateTime(x.uploadedAt)}, {x.uploadedBy}{x.replacedAt ? `. Replaced ${fmtDateTime(x.replacedAt)}` : x.replacesId ? ". New copy" : ""}.
                        {x.onServer ? (x.pcCopiedAt ? " Copied to the office PC." : " Not on the office PC yet.") : " On the office PC only."}</div>
                    </div>
                    {actions(x, "row")}
                  </div>
                ))}</div> : null}
              </div>
            );
          })}
        </div>
      ) : <div className="empty" style={{ paddingTop: 6 }}>No documents attached yet.</div>}
      {d && d.documents.some((x) => x.replacedAt) ? <div style={{ padding: "8px 18px 14px" }}><button className="linkbtn" onClick={() => setHistory(!history)}>{history ? "Hide earlier copies" : `Show earlier copies (${d.documents.filter((x) => x.replacedAt).length})`}</button></div> : null}
      <input ref={replaceInput} type="file" hidden accept="application/pdf,image/jpeg,image/png,image/webp" onChange={(e) => { const f = e.target.files?.[0]; if (f) void replace(f); else setReplacing(null); e.target.value = ""; }} />
      {viewing ? <DocViewer doc={viewing} onClose={() => setViewing(null)} /> : null}
      {camera ? <CameraCapture title={`Take photo: ${d?.checklist.find((c) => String(c.documentTypeId) === typeId)?.name ?? "document"}`} onClose={() => setCamera(false)}
        onSave={async (file) => {
          const error = await uploadFile(jobId, typeId, file);
          if (error) { toast("r", error); return false; }
          toast("g", "Photo attached.");
          qc.invalidateQueries({ queryKey: ["documents", jobId] });
          qc.invalidateQueries({ queryKey: ["job", String(jobId)] });
          return true;
        }} /> : null}

    </div>
  );
}
