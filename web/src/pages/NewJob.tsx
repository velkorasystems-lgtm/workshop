import { useEffect, useState, type ReactNode } from "react";
import { SuggestInput } from "../Suggest";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, Navigate, useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Car, Check, CircleCheck, Plus, Printer, Search, ShieldCheck, SprayCan, Trash2, UserPlus, Wrench } from "lucide-react";
import { api, ApiError } from "../api";
import type { BodyType, CustomerDetail, CustomerRow, Insurer, Job, JobCategory, VehicleLookup, VehicleMatch } from "../types";
import { BODY, Chip, Crumbs, Field, Plate, fmtDate, toast, todayIso } from "../ui";
import { DocumentsPanel } from "./Documents";
import { JobBar } from "../JobBar";

const BODIES = Object.keys(BODY) as BodyType[];
/** Document type 2 is the vehicle inventory sheet; uploading it completes the check-in. */
export const INVENTORY_SHEET_TYPE = 2;

const KINDS: { c: JobCategory; name: string; text: string; icon: ReactNode }[] = [
  { c: "Insurance", name: "Insurance claim", text: "Each claim form gets its own estimate, assessor and invoice", icon: <ShieldCheck size={22} /> },
  { c: "Personal", name: "Personal body and paint", text: "Work the customer pays for himself", icon: <SprayCan size={22} /> },
  { c: "Mechanical", name: "Mechanical", text: "Service or repair, paid by the customer", icon: <Wrench size={22} /> },
];

type Claim = { insurerId: string; claimNo: string; policyNo: string; accidentDate: string };
const emptyClaim: Claim = { insurerId: "", claimNo: "", policyNo: "", accidentDate: "" };

/** One numbered row of the job form. A finished row folds into a one line summary. */
function FormRow({ n, title, done, summary, children }: { n: number; title: string; done?: boolean; summary?: ReactNode; children?: ReactNode }) {
  return (
    <section className={`jrow ${done ? "done" : ""}`} aria-label={title}>
      <div className="jrow-hd"><span className="n">{done ? <Check size={15} strokeWidth={3} /> : n}</span><h3>{title}</h3>{summary ? <div className="jrow-sum">{summary}</div> : null}</div>
      {children ? <div className="jrow-body">{children}</div> : null}
    </section>
  );
}

export function NewJobPage() {
  const nav = useNavigate();
  const qc = useQueryClient();
  const [params] = useSearchParams();
  const insurers = useQuery({ queryKey: ["insurers"], queryFn: () => api.get<Insurer[]>("/api/insurers") });

  // Row 1: the vehicle number first. A car that has been here before shows its last owner; the same car can come
  // back with a new owner, so the owner is chosen after the car.
  const [plateStep, setPlateStep] = useState(true);
  const [mode, setMode] = useState<"search" | "customer" | "new">("search");
  const [q, setQ] = useState("");
  const matches = useQuery({
    queryKey: ["customer-list", q.trim()],
    queryFn: () => api.get<CustomerRow[]>(`/api/customer-list?q=${encodeURIComponent(q.trim())}`),
    enabled: mode === "search" && q.trim().length >= 2,
  });
  const [customer, setCustomer] = useState<CustomerDetail | null>(null);
  const [vehicleId, setVehicleId] = useState<number | "new" | null>("new");
  const [province, setProvince] = useState("WP");
  const [plate, setPlate] = useState("");
  const [make, setMake] = useState("");
  const [model, setModel] = useState("");
  const [body, setBody] = useState<BodyType | "">("");
  const [found, setFound] = useState<VehicleLookup | null>(null);
  const [looked, setLooked] = useState("");
  const [customerName, setCustomerName] = useState("");
  const [customerPhone, setCustomerPhone] = useState("");
  const [customerAddress, setCustomerAddress] = useState("");

  // Row 2: the kinds of work, the claim forms and the visit.
  const [kinds, setKinds] = useState<JobCategory[]>(["Insurance"]);
  const [claims, setClaims] = useState<Claim[]>([{ ...emptyClaim }]);
  const [promised, setPromised] = useState("");
  const [mileage, setMileage] = useState("");
  const [notes, setNotes] = useState("");
  const [err, setErr] = useState<{ field: string | null; message: string } | null>(null);
  const [busy, setBusy] = useState(false);

  // keepPlate: the car was typed in first, so it stays as typed whoever the owner is.
  const chooseCustomer = async (id: number, plateHint?: string | null, keepPlate = false) => {
    try {
      const c = await api.get<CustomerDetail>(`/api/customers/${id}`);
      setCustomer(c); setMode("customer"); setQ("");
      const hint = plateHint ? c.vehicles.find((v) => v.plateNo === plateHint.toUpperCase()) : null;
      if (hint) setVehicleId(hint.id);
      else if (keepPlate) setVehicleId("new");
      else setVehicleId(c.vehicles.length === 1 ? c.vehicles[0].id : c.vehicles.length === 0 ? "new" : null);
    } catch { toast("r", "That customer could not be loaded."); }
  };
  useEffect(() => {
    const id = params.get("customer");
    if (id) { setPlateStep(false); void chooseCustomer(Number(id), params.get("plate")); }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const startNew = () => { setMode("new"); setCustomer(null); setVehicleId("new"); setCustomerName(/\d{6,}/.test(q) ? "" : q.trim()); setCustomerPhone(/\d{6,}/.test(q) ? q.trim() : ""); setQ(""); };
  const reset = () => { setPlateStep(true); setMode("search"); setCustomer(null); setVehicleId("new"); setPlate(""); setFound(null); setLooked(""); setMake(""); setModel(""); setBody(""); setQ(""); };
  const sameOwner = () => { if (!found) return; setPlateStep(false); void chooseCustomer(found.customerId, found.plateNo); };
  const otherOwner = () => { setPlateStep(false); setMode("search"); setCustomer(null); setVehicleId("new"); };
  const plateKey = plate.replace(/[^a-z0-9]/gi, "").toUpperCase();
  // Saved vehicles drop down while the number is typed.
  const plateMatches = useQuery({
    queryKey: ["vehicle-search", plateKey], enabled: plateStep && plateKey.length >= 2 && !found,
    queryFn: () => api.get<VehicleMatch[]>(`/api/vehicles?q=${encodeURIComponent(plateKey)}`),
  });
  const dropdown = plateStep && !found && plateKey.length >= 2 ? (plateMatches.data ?? []).filter((m) => m.plateNo.replace(/[^a-z0-9]/gi, "").toUpperCase() !== plateKey || looked !== plateKey) : [];
  const pickVehicle = async (m: VehicleMatch) => {
    const key = m.plateNo.replace(/[^a-z0-9]/gi, "").toUpperCase();
    setPlate(m.plateNo); setProvince(m.province); setLooked(key);
    try {
      const v = await api.get<VehicleLookup>(`/api/vehicles/${encodeURIComponent(key)}`);
      setFound(v); setMake(v.make); setModel(v.model); setBody(v.bodyType);
    } catch { setFound(null); }
  };
  const lookedUp = plateKey.length >= 5 && looked === plateKey && dropdown.length === 0;

  // A typed vehicle number is looked up, so a car that has been here before fills itself in.
  const typingPlate = vehicleId === "new";
  useEffect(() => {
    if (!typingPlate) return;
    const key = plate.replace(/[^a-z0-9]/gi, "").toUpperCase();
    if (key.length < 5 || key === looked) return;
    const t = setTimeout(async () => {
      setLooked(key);
      try {
        const v = await api.get<VehicleLookup>(`/api/vehicles/${encodeURIComponent(key)}`);
        setFound(v); setProvince(v.province); setMake(v.make); setModel(v.model); setBody(v.bodyType);
      } catch (e) { if (e instanceof ApiError && e.status === 404) setFound(null); }
    }, 400);
    return () => clearTimeout(t);
  }, [plate, looked, typingPlate]);

  const chosenVehicle = customer && typeof vehicleId === "number" ? customer.vehicles.find((v) => v.id === vehicleId) ?? null : null;
  const ownerChange = found && (mode === "new" || (customer && found.customerId !== customer.id));
  const toggle = (c: JobCategory) => setKinds(kinds.includes(c) ? kinds.filter((x) => x !== c) : [...kinds, c]);
  const insurance = kinds.includes("Insurance");
  const setClaim = (i: number, patch: Partial<Claim>) => setClaims(claims.map((c, k) => (k === i ? { ...c, ...patch } : c)));

  const check = (): [string, string] | null => {
    if (plateStep && !plate.trim()) return ["plateNo", "Enter the vehicle number."];
    if (plateStep && found) return ["owner", "Is it the same owner? Choose below."];
    if (plateStep && !found) return ["owner", "Choose the owner below."];
    if (mode === "search") return ["customer", "Find the owner, or choose New customer."];
    if (vehicleId === null) return ["vehicle", "Choose the vehicle, or Another vehicle."];
    if (vehicleId === "new" && !plate.trim()) return ["plateNo", "Enter the vehicle number."];
    if (vehicleId === "new" && !found && !model.trim()) return ["model", "Enter the model."];
    if (vehicleId === "new" && !found && !body) return ["bodyType", "Choose the body type."];
    if (mode === "new" && !customerName.trim()) return ["customerName", "Enter the customer name."];
    if (mode === "new" && !customerPhone.trim()) return ["customerPhone", "Enter the customer phone."];
    if (kinds.length === 0) return ["categories", "Tick at least one kind of work."];
    if (insurance) for (const [i, c] of claims.entries()) {
      if (!c.insurerId) return [`claim${i}`, `Choose the insurance company${claims.length > 1 ? ` of claim ${i + 1}` : ""}.`];
      if (i > 0 && !c.claimNo.trim()) return [`claim${i}`, `Enter the claim number of claim ${i + 1}.`];
      if (!c.accidentDate) return [`claim${i}`, `Enter the accident date${claims.length > 1 ? ` of claim ${i + 1}` : ""}.`];
    }
    return null;
  };

  const open = async () => {
    const miss = check();
    if (miss) { setErr({ field: miss[0], message: miss[1] }); return; }
    setErr(null); setBusy(true);
    const v = chosenVehicle;
    const [first, ...more] = insurance ? claims : [];
    try {
      const res = await api.post<{ id: number; jobNo: string }>("/api/jobs", {
        jobType: insurance ? "Insurance" : kinds.includes("Personal") ? "Personal" : "Mechanical",
        categories: kinds,
        customerId: customer?.id ?? null,
        customerName, customerPhone, customerAddress,
        province: v ? v.province : province, plateNo: v ? v.plateNo : plate, make: v ? v.make : make, model: v ? v.model : model,
        bodyType: v ? v.bodyType : body || null,
        insurerId: first ? Number(first.insurerId) : null, claimNo: first?.claimNo ?? "", policyNo: "", accidentDate: first?.accidentDate || null,
        moreClaims: more.map((c) => ({ insurerId: Number(c.insurerId), claimNo: c.claimNo, policyNo: "", accidentDate: c.accidentDate || null })),
        vehicleInAt: null, mileageIn: mileage ? Number(mileage) : null, notes,
        promisedOn: promised || null, advisorId: null, assessorName: "",
      });
      toast("g", `Job ${res.jobNo} opened.`);
      qc.invalidateQueries({ queryKey: ["jobs"] });
      qc.invalidateQueries({ queryKey: ["home"] });
      nav(`/jobs/${res.id}/check-in`);
    } catch (ex) {
      setErr(ex instanceof ApiError ? { field: ex.field, message: ex.message } : { field: null, message: "Could not open the job." });
    } finally { setBusy(false); }
  };
  const fe = (f: string) => (err?.field === f ? err.message : null);
  const shownError = err && !["plateNo", "model", "bodyType", "customerName", "customerPhone", "customerAddress", "insurerId", "accidentDate", "claimNo",
    "advisorId", "promisedOn", "mileageIn", "notes", "assessorName"].includes(err.field ?? "") && !err.field?.startsWith("claim") ? err.message : null;

  return (
    <>
      <div className="ph"><div><Crumbs items={[["Job cards", "/jobs"], ["New job"]]} /><h1>Open a new job</h1>
        <p>Start with the vehicle number, then the owner, tick the kinds of work and check the car in. Check-in can be finished later from the job card.</p></div>
        <div className="acts"><button type="button" className="btn" onClick={() => nav(-1)}>Cancel</button></div></div>

      <div className="jform">
        <FormRow n={1} title="Vehicle and owner">
          {plateStep ? (
            <div style={{ display: "grid", gap: 14 }}>
              <div className="grid" style={{ gridTemplateColumns: "110px minmax(0, 260px)", gap: 12 }}>
                <Field label="Province"><input className="inp" value={province} maxLength={4} onChange={(e) => setProvince(e.target.value.toUpperCase())} /></Field>
                <Field label="Vehicle number" error={fe("plateNo")}><div style={{ position: "relative" }}><div className="inpicon"><Search size={17} /><input className="inp" autoFocus value={plate} placeholder="CAB-7735"
                  onChange={(e) => { setPlate(e.target.value.toUpperCase()); if (found) { setFound(null); setLooked(""); } }} /></div>
                  {dropdown.length ? (
                    <div className="custlist floating platelist" role="listbox" aria-label="Vehicles on record">
                      {dropdown.map((m) => (
                        <button type="button" role="option" aria-selected={false} key={m.vehicleId} onClick={() => void pickVehicle(m)}>
                          <b><Plate province={m.province} no={m.plateNo} /> {`${m.make} ${m.model}`.trim()}</b>
                          <span>{m.customerName}, {m.customerPhone}{m.jobs ? `, ${m.jobs} job${m.jobs === 1 ? "" : "s"}` : ""}</span></button>
                      ))}
                    </div>) : null}</div></Field>
              </div>
              {found ? (
                <div className="ownerpick">
                  <div><CircleCheck size={16} style={{ verticalAlign: -3 }} /> <b>{found.make} {found.model}</b> has been here before
                    {found.pastJobs.length ? `, ${found.pastJobs.length} job${found.pastJobs.length === 1 ? "" : "s"}, last ${fmtDate(found.pastJobs[0].vehicleInAt)}` : ""}.
                    <div className="muted">Last owner: <b>{found.customerName}</b>, {found.customerPhone}</div></div>
                  <div className="row" style={{ gap: 10, flexWrap: "wrap" }}>
                    <button type="button" className="btn pri" onClick={sameOwner}><Check size={16} />Same owner, {found.customerName}</button>
                    <button type="button" className="btn" onClick={otherOwner}><UserPlus size={16} />The owner is someone else</button>
                  </div>
                </div>
              ) : lookedUp ? (
                <div style={{ display: "grid", gap: 12 }}>
                  <div className="note b">This vehicle is new to the garage. Enter its details, then the owner.</div>
                  <div className="grid" style={{ gridTemplateColumns: "1fr 1fr 1fr", gap: 12 }}>
                    <Field label="Make"><SuggestInput field="vehicle.make" className="inp" value={make} onChange={setMake} placeholder="Toyota" /></Field>
                    <Field label="Model" error={fe("model")}><SuggestInput field="vehicle.model" className="inp" value={model} onChange={setModel} placeholder="Axio" /></Field>
                    <Field label="Body type" error={fe("bodyType")}><select className="inp" value={body} onChange={(e) => setBody(e.target.value as BodyType)}>
                      <option value="">Choose</option>{BODIES.map((b) => <option key={b} value={b}>{BODY[b]}</option>)}</select></Field>
                  </div>
                  <div className="row"><button type="button" className="btn pri" disabled={!model.trim() || !body} onClick={otherOwner}>Next, the owner</button></div>
                </div>
              ) : <span className="muted sm">Type the number as on the plate. A vehicle that has been here before fills itself in.</span>}
              {fe("owner") ? <div className="ferr">{fe("owner")}</div> : null}
            </div>
          ) : (<>
          {vehicleId === "new" && plate ? (
            <div className="note g row" style={{ justifyContent: "space-between", marginBottom: 14 }}>
              <span className="row" style={{ gap: 10 }}><Plate province={province} no={plate} /><span><b>{found ? `${found.make} ${found.model}` : `${make} ${model}`.trim()}</b>{found ? ", on record" : ", new to the garage"}</span></span>
              <button type="button" className="btn sm" onClick={reset}>Change vehicle</button>
            </div>
          ) : null}
          {mode === "search" ? (
            <div className="custpick">
              <Field label={plate ? "Who owns it now? Find him by name or phone" : "Find the customer by name, phone or any of his vehicle numbers"} error={fe("customer")}>
                <div className="inpicon"><Search size={17} /><input className="inp" autoFocus value={q} onChange={(e) => setQ(e.target.value)} placeholder="Type at least 2 letters" /></div></Field>
              {q.trim().length >= 2 && matches.data ? (
                <div className="custlist">
                  {matches.data.slice(0, 8).map((c) => (
                    <button type="button" key={c.id} onClick={() => chooseCustomer(c.id, null, !!plate)}><b>{c.name}</b><span>{c.phone}, {c.vehicles} vehicle{c.vehicles === 1 ? "" : "s"}, {c.jobs} job{c.jobs === 1 ? "" : "s"}</span></button>
                  ))}
                  {matches.data.length === 0 ? <div className="muted" style={{ padding: "8px 12px" }}>No customer found.</div> : null}
                </div>
              ) : null}
              <div className="row" style={{ marginTop: 12 }}><button type="button" className="btn" onClick={startNew}><UserPlus size={16} />New customer</button>
                <span className="muted sm">Not registered yet? Enter him with his vehicle.</span></div>
            </div>
          ) : (
            <div style={{ display: "grid", gap: 14 }}>
              {customer ? (
                <div className="note g row" style={{ justifyContent: "space-between" }}>
                  <span>Regular customer <b>{customer.name}</b>, {customer.phone}{customer.address ? `, ${customer.address}` : ""}</span>
                  <button type="button" className="btn sm" onClick={reset}>Change customer</button>
                </div>
              ) : (
                <div style={{ display: "grid", gap: 12 }}>
                  <div className="row" style={{ justifyContent: "space-between" }}><b>New customer</b><button type="button" className="btn sm" onClick={reset}>Search instead</button></div>
                  <div className="grid" style={{ gridTemplateColumns: "1fr 1fr", gap: 12 }}>
                    <Field label="Customer name" error={fe("customerName")}><input className="inp" value={customerName} onChange={(e) => setCustomerName(e.target.value)} /></Field>
                    <Field label="Phone" error={fe("customerPhone")}><input className="inp" inputMode="tel" value={customerPhone} onChange={(e) => setCustomerPhone(e.target.value)} /></Field>
                  </div>
                  <Field label="Address" error={fe("customerAddress")}><input className="inp" value={customerAddress} onChange={(e) => setCustomerAddress(e.target.value)} /></Field>
                </div>
              )}
              {customer && customer.vehicles.length > 0 && !(vehicleId === "new" && plate) ? (
                <div>
                  <div className="lab2">Which vehicle?</div>
                  <div className="vpick" role="radiogroup" aria-label="Vehicle">
                    {customer.vehicles.map((v) => (
                      <button type="button" key={v.id} role="radio" aria-checked={vehicleId === v.id} className={vehicleId === v.id ? "on" : ""} onClick={() => setVehicleId(v.id)}>
                        <Plate province={v.province} no={v.plateNo} /><span>{v.make} {v.model}</span><em>{v.jobs} job{v.jobs === 1 ? "" : "s"}{v.lastVisit ? `, last ${fmtDate(v.lastVisit)}` : ""}</em>
                      </button>
                    ))}
                    <button type="button" role="radio" aria-checked={vehicleId === "new"} className={vehicleId === "new" ? "on" : ""} onClick={() => { setVehicleId("new"); setPlate(""); setFound(null); setLooked(""); }}>
                      <Car size={22} /><span>Another vehicle</span><em>Not on his record yet</em></button>
                  </div>
                  {fe("vehicle") ? <div className="ferr">{fe("vehicle")}</div> : null}
                </div>
              ) : null}
              {vehicleId === "new" && !plate ? (
                <div style={{ display: "grid", gap: 12 }}>
                  <div className="grid" style={{ gridTemplateColumns: "110px 1fr 1fr 1fr 1fr", gap: 12 }}>
                    <Field label="Province"><input className="inp" value={province} maxLength={4} onChange={(e) => setProvince(e.target.value.toUpperCase())} /></Field>
                    <Field label="Vehicle number" error={fe("plateNo")}><input className="inp" value={plate} placeholder="CAB-7735"
                      onChange={(e) => { setPlate(e.target.value.toUpperCase()); if (found) { setFound(null); setLooked(""); } }} /></Field>
                    <Field label="Make"><SuggestInput field="vehicle.make" className="inp" value={make} onChange={setMake} disabled={!!found} placeholder="Toyota" /></Field>
                    <Field label="Model" error={fe("model")}><SuggestInput field="vehicle.model" className="inp" value={model} onChange={setModel} disabled={!!found} placeholder="Axio" /></Field>
                    <Field label="Body type" error={fe("bodyType")}><select className="inp" value={body} onChange={(e) => setBody(e.target.value as BodyType)}>
                      <option value="">Choose</option>{BODIES.map((b) => <option key={b} value={b}>{BODY[b]}</option>)}</select></Field>
                  </div>
                  {found ? (
                    <div className={`note ${ownerChange ? "a" : "g"}`}>
                      <CircleCheck size={15} style={{ verticalAlign: -3 }} /> {found.make} {found.model} has been here before{found.pastJobs.length ? ` (${found.pastJobs.length} job${found.pastJobs.length === 1 ? "" : "s"}, last ${fmtDate(found.pastJobs[0].vehicleInAt)})` : ""}.
                      {ownerChange ? ` It is on record under ${found.customerName}. Opening this job moves it to ${customer?.name ?? (customerName || "the new customer")}.` : ""}
                    </div>
                  ) : null}
                </div>
              ) : null}
              {plate && found && ownerChange ? (
                <div className="note a">{plate} is on record under {found.customerName}. Opening this job moves it to {customer?.name ?? (customerName || "the new owner")}.</div>
              ) : null}
            </div>
          )}
          </>)}
        </FormRow>

        <FormRow n={2} title="Job type and claims">
          <div style={{ display: "grid", gap: 16 }}>
            <div>
              <div className="lab2">What work is on this visit? Tick all that apply.</div>
              <div className="grid" style={{ gridTemplateColumns: "repeat(3, minmax(0, 1fr))", gap: 12 }}>
                {KINDS.map((x) => (
                  <button key={x.c} type="button" className={`typecard ${kinds.includes(x.c) ? "on" : ""}`} onClick={() => toggle(x.c)} aria-pressed={kinds.includes(x.c)}>
                    <span className="tile">{kinds.includes(x.c) ? <Check size={22} strokeWidth={3} /> : x.icon}</span><div><b>{x.name}</b><span>{x.text}</span></div>
                  </button>
                ))}
              </div>
              {fe("categories") ? <div className="ferr">{fe("categories")}</div> : null}
              {insurance && kinds.length > 1 ? <p className="muted sm" style={{ margin: "8px 0 0" }}>The {kinds.filter((k) => k !== "Insurance").map((k) => k.toLowerCase()).join(" and ")} work gets its own estimate, billed to the customer and kept apart from the claims.</p> : null}
            </div>

            {insurance ? (
              <div className="claims">
                {claims.map((c, i) => (
                  <div className="claimrow" key={i}>
                    <div className="row" style={{ justifyContent: "space-between" }}><b>{claims.length > 1 ? `Claim ${i + 1}` : "Insurance claim"}</b>
                      {i > 0 ? <button type="button" className="btn sm" onClick={() => setClaims(claims.filter((_, k) => k !== i))}><Trash2 size={14} />Remove</button> : null}</div>
                    <div className="grid" style={{ gridTemplateColumns: "1.3fr 1fr 1fr", gap: 12 }}>
                      <Field label="Insurance company"><select className="inp" value={c.insurerId} onChange={(e) => setClaim(i, { insurerId: e.target.value })}>
                        <option value="">{insurers.data?.length ? "Choose" : "Add insurers in Settings first"}</option>
                        {insurers.data?.filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
                      <Field label="Claim or BL number"><input className="inp" value={c.claimNo} onChange={(e) => setClaim(i, { claimNo: e.target.value })} /></Field>
                      <Field label="Accident date"><input className="inp" type="date" max={todayIso()} value={c.accidentDate} onChange={(e) => setClaim(i, { accidentDate: e.target.value })} /></Field>
                    </div>
                    {fe(`claim${i}`) || (i === 0 && (fe("insurerId") || fe("accidentDate") || fe("claimNo"))) ? <div className="ferr">{fe(`claim${i}`) ?? fe("insurerId") ?? fe("accidentDate") ?? fe("claimNo")}</div> : null}
                  </div>
                ))}
                {fe("moreClaims") ? <div className="ferr">{fe("moreClaims")}</div> : null}
                <div className="row"><button type="button" className="btn sm" onClick={() => setClaims([...claims, { ...emptyClaim }])}><Plus size={15} />Add another claim form</button>
                  <span className="muted sm">For a customer who brings more than one claim for this car.</span></div>
              </div>
            ) : null}

            <div className="grid" style={{ gridTemplateColumns: "repeat(2, minmax(0, 220px))", gap: 12 }}>
              <Field label="Promised delivery" error={fe("promisedOn")}><input className="inp" type="date" min={todayIso()} value={promised} onChange={(e) => setPromised(e.target.value)} /></Field>
              <Field label="Mileage in (km)" error={fe("mileageIn")}><input className="inp" inputMode="numeric" value={mileage} onChange={(e) => setMileage(e.target.value.replace(/\D/g, ""))} /></Field>
            </div>
            <Field label="What the customer says" error={fe("notes")}><textarea className="inp" rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          </div>
        </FormRow>

        <FormRow n={3} title="Check-in" summary={<span className="muted">Print the inventory sheet and attach the signed copy after the job is opened.</span>} />

        {shownError ? <div className="note r">{shownError}</div> : null}
        <div className="row" style={{ justifyContent: "flex-end" }}>
          <button type="button" className="btn" onClick={() => nav(-1)}>Cancel</button>
          <button type="button" className="btn pri big" disabled={busy} onClick={open}>{busy ? "Opening..." : "Open job and check in"}</button>
        </div>
      </div>
    </>
  );
}

/**
 * Row 3 of the job form, also reached from the job card while the check-in is incomplete:
 * print the inventory sheet, set the service advisor, and attach the signed sheet with files or the camera.
 */
export function CheckInPage() {
  const { id } = useParams();
  const nav = useNavigate();
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  if (job.isLoading) return <div className="loading">Loading...</div>;
  if (!job.data) return <div className="note r">Job not found.</div>;
  const j = job.data;
  const claims = j.estimates.filter((e) => e.isClaim).length + (j.jobType === "Insurance" ? 1 : 0);
  return (
    <>
      <JobBar jobId={j.id} />
      <div className="ph"><div><Crumbs items={[["Job cards", "/jobs"], [j.jobNo, `/jobs/${j.id}`], ["Check-in"]]} /><h1>Check-in, {j.jobNo}</h1>
        <p>Print the inventory sheet, check the car with the customer and get both signatures. Then attach the signed sheet here: scan it with the camera or attach a file.</p></div>
        <div className="acts">
          <button className="btn" onClick={() => nav(`/jobs/${j.id}`)}>{j.inventorySheetAt ? "Go to the job card" : "Skip for now"}</button>
          {j.inventorySheetAt ? <button className="btn pri" onClick={() => nav(`/jobs/${j.id}`)}><Check size={17} />Check-in complete</button> : null}
        </div></div>
      <div className="jform">
        <FormRow n={1} title="Customer and vehicle" done summary={<><Plate province={j.vehicle.province} no={j.vehicle.plateNo} /><span><b>{j.vehicle.make} {j.vehicle.model}</b>, {j.customer.name}, {j.customer.phone}</span></>} />
        <FormRow n={2} title="Job type and claims" done summary={<span>{j.categories.join(", ")}{claims ? `. ${claims} claim${claims === 1 ? "" : "s"}${j.insurer ? `, ${j.insurer.name}` : ""}` : ""}</span>} />
        <FormRow n={3} title="Check-in" summary={j.inventorySheetAt ? <Chip kind="g"><Check size={13} />Signed sheet attached</Chip> : <Chip kind="a">Signed inventory sheet missing</Chip>}>
          <div style={{ display: "grid", gap: 16 }}>
            <div><div className="lab2">1. Print the sheet with this job's details filled in</div>
              <Link className="btn" to={`/print/inventory-sheet/${j.id}`}><Printer size={17} />Print the inventory sheet</Link></div>
            <div className="lab2" style={{ marginBottom: -8 }}>2. Attach the signed sheet, and the claim form and photos if you have them</div>
            <DocumentsPanel jobId={j.id} focusTypeId={INVENTORY_SHEET_TYPE} title="Check-in papers and photos" />
          </div>
        </FormRow>
      </div>
    </>
  );
}

/** Old links to the four step wizard go to the check-in page. */
export function OldWizardRedirect() {
  const { id } = useParams();
  return <Navigate to={`/jobs/${id}/check-in`} replace />;
}
