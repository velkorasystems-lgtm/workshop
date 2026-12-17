import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate, useParams } from "react-router-dom";
import { Building2, Printer, UserRound } from "lucide-react";
import { api } from "../api";
import type { Estimate, Insurer, Job, Profile } from "../types";
import { Crumbs, Field, Plate, can, jobClaims, todayIso, useMe, type ClaimRef } from "../ui";
import { JobBar } from "../JobBar";

export type LetterKind = "claim-release" | "claim-and-towing" | "towing-release" | "advance-customer" | "advance-garage" | "delivery-order";

/** The letters the garages used to type by hand for each claim. "From" says whose name and signature go on it. */
export const LETTERS: { kind: LetterKind; name: string; from: "customer" | "garage"; use: string }[] = [
  { kind: "claim-release", name: "Claim release", from: "customer", use: "The customer asks the insurer to pay the claim to the garage's account." },
  { kind: "claim-and-towing", name: "Claim and towing release", from: "customer", use: "The same, with the towing charges added to the claim." },
  { kind: "towing-release", name: "Towing charges release", from: "customer", use: "Only the carrier towing charges, paid to the garage." },
  { kind: "advance-customer", name: "Advance payment, from the customer", from: "customer", use: "The customer asks for an advance to be paid to the garage so the repair can go on." },
  { kind: "advance-garage", name: "Advance payment, from the garage", from: "garage", use: "The garage asks the insurer for an advance, on the garage's letterhead." },
  { kind: "delivery-order", name: "Delivery order request", from: "garage", use: "The garage asks the insurer for a delivery order for the parts you tick." },
];

/** The claim a letter is about, with the insurer's address. With one claim on the job it is that one. */
export function useLetterClaim(job: Job | undefined, claimId: number | null) {
  const insurers = useQuery({ queryKey: ["insurers"], queryFn: () => api.get<Insurer[]>("/api/insurers") });
  if (!job) return { claims: [] as ClaimRef[], claim: null, address: "" };
  const claims = jobClaims(job, insurers.data);
  const claim = claims.find((c) => c.estimateId === claimId) ?? claims[0] ?? null;
  const main = job.estimates.find((e) => e.label === "Main");
  const insurerId = claim && claim.estimateId !== main?.id ? job.estimates.find((e) => e.id === claim.estimateId)?.insurerId : job.insurer?.id;
  const ins = insurers.data?.find((i) => i.id === insurerId);
  return { claims, claim, address: ins?.address || (claim?.estimateId === main?.id ? job.insurer?.address : "") || claim?.insurer || "" };
}

/** Spare parts the insurer covers on one claim: its estimate and the supplementaries to it (not the customer's own work). */
export function useInsuredParts(job: Job | undefined, claimId?: number | null) {
  const ests = useQuery({
    queryKey: ["job-estimates", job?.id, job?.estimates.map((e) => e.id).join()],
    queryFn: () => Promise.all(job!.estimates.map((e) => api.get<Estimate>(`/api/estimates/${e.id}`))),
    enabled: !!job,
  });
  const mainId = job?.estimates.find((e) => e.label === "Main")?.id;
  return useMemo(() => (ests.data ?? []).filter((e) => !e.paidByCustomer)
    .filter((e) => claimId == null || (e.isClaim ? e.id : e.claimEstimateId ?? mainId) === claimId)
    .flatMap((e) => e.summary.lines.filter((l) => l.effectiveSection === "Parts" && l.state !== "NotAllowed").map((l) => ({
      id: l.lineId, description: l.description, estimate: e.label, claim: e.isClaim ? e.id : e.claimEstimateId ?? mainId ?? 0,
      quantity: e.lines.find((x) => x.id === l.lineId)?.quantity ?? 1, approved: l.state === "Approved" || l.state === "InGroup" }))), [ests.data, claimId, mainId]);
}

export function LettersPage() {
  const { id } = useParams();
  const nav = useNavigate();
  const me = useMe();
  const job = useQuery({ queryKey: ["job", id], queryFn: () => api.get<Job>(`/api/jobs/${id}`) });
  const profile = useQuery({ queryKey: ["profile"], queryFn: () => api.get<Profile>("/api/settings/profile") });
  const [claimId, setClaimId] = useState<number | null>(null);
  const lc = useLetterClaim(job.data, claimId);
  const parts = useInsuredParts(job.data, lc.claim?.estimateId ?? null);
  const [kind, setKind] = useState<LetterKind>("claim-release");
  const [date, setDate] = useState(todayIso());
  const [picked, setPicked] = useState<number[]>([]);
  const j = job.data;
  const p = profile.data;
  if (!j || !p) return <div className="loading">Loading...</div>;
  if (!lc.claim) return <div className="note a">Letters to the insurer are for jobs with an insurance claim.</div>;
  const claim = lc.claim;
  const letter = LETTERS.find((l) => l.kind === kind)!;
  const missing: string[] = [];
  if (letter.kind !== "delivery-order" && (!p.bankAccountNo || !p.bankName)) missing.push("the garage's bank account");
  if (letter.from === "garage" && !p.letterSignatory) missing.push("who signs the garage's letters");
  const noAddress = lc.address === claim.insurer;
  const open = () => nav(`/print/letter/${j.id}?kind=${kind}&date=${date}&claim=${claim.estimateId}${kind === "delivery-order" ? `&parts=${picked.join(",")}` : ""}`);

  return (
    <>
      <JobBar jobId={id} />
      <div className="ph"><div>
        <Crumbs items={[["Job cards", "/jobs"], [j.jobNo, `/jobs/${j.id}`], ["Letters"]]} />
        <div className="row" style={{ gap: 12 }}><h1>Letters to {claim.insurer}</h1><Plate province={j.vehicle.province} no={j.vehicle.plateNo} size="lg" /></div>
        <p>Choose the letter. It is filled in from the job card, ready to print and sign. Printing it is noted on the job's activity list.</p>
      </div></div>

      <div className="grid" style={{ gridTemplateColumns: "minmax(0,1fr) 360px", alignItems: "start" }}>
        <div className="panel" style={{ padding: 8 }}>
          {LETTERS.map((l) => (
            <button key={l.kind} className={`letter-pick${kind === l.kind ? " on" : ""}`} onClick={() => setKind(l.kind)}>
              <span className="tile sm">{l.from === "customer" ? <UserRound size={18} /> : <Building2 size={18} />}</span>
              <span><b>{l.name}</b><span className="muted sm">{l.use}</span></span>
              <span className="muted sm" style={{ whiteSpace: "nowrap" }}>Signed by the {l.from}</span>
            </button>
          ))}
        </div>
        <div className="panel" style={{ padding: "16px 20px", display: "grid", gap: 12 }}>
          <b style={{ fontSize: 16 }}>{letter.name}</b>
          {lc.claims.length > 1 ? <Field label="Which claim">
            <select className="inp" value={claim.estimateId} onChange={(e) => { setClaimId(Number(e.target.value)); setPicked([]); }}>
              {lc.claims.map((c) => <option key={c.estimateId} value={c.estimateId}>{c.insurer}, claim {c.claimNo || "no number"}</option>)}
            </select></Field> : null}
          <Field label="Date on the letter"><input className="inp" type="date" value={date} max={todayIso()} onChange={(e) => setDate(e.target.value)} /></Field>
          {kind === "delivery-order" ? (
            <div style={{ display: "grid", gap: 6 }}>
              <span className="muted sm">Parts to ask for</span>
              {parts.length === 0 ? <div className="muted">No spare parts on the insurer's estimates.</div> : parts.map((x) => (
                <label key={x.id} className="row chk"><input type="checkbox" checked={picked.includes(x.id)}
                  onChange={(e) => setPicked(e.target.checked ? [...picked, x.id] : picked.filter((y) => y !== x.id))} />{x.description}<span className="muted sm">{x.estimate}</span></label>
              ))}
            </div>
          ) : null}
          {missing.length ? <div className="note a">Add {missing.join(" and ")} in Settings first{can(me, "SettingsManage") ? <>: <Link to="/settings">open Settings</Link></> : ""}.</div> : null}
          {noAddress ? <div className="note b">{claim.insurer} has no address yet, so the letter shows only its name.{can(me, "InsurersManage") ? <> Add it in <Link to="/settings">Settings</Link>.</> : ""}</div> : null}
          <button className="btn pri" style={{ justifySelf: "start" }} disabled={missing.length > 0 || (kind === "delivery-order" && picked.length === 0)} onClick={open}><Printer size={17} />Open the letter</button>
        </div>
      </div>
    </>
  );
}
