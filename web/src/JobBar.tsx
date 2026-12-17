import { useQuery } from "@tanstack/react-query";
import { NavLink } from "react-router-dom";
import { ArrowLeft, Camera, ClipboardCheck, FileText, Calculator, ShoppingCart, ReceiptText } from "lucide-react";
import { api } from "./api";
import type { Job } from "./types";
import { Plate, can, useMe } from "./ui";
import { seesMoney } from "./pages/Invoices";

/**
 * The bar of shortcuts on every page that belongs to one job: back to the job card and on to its estimate, work order,
 * parts, costing, photos and invoices, so nobody has to go through the menus to move between them.
 */
export function JobBar({ jobId }: { jobId: number | string | undefined }) {
  const me = useMe();
  const job = useQuery({ queryKey: ["job", String(jobId)], queryFn: () => api.get<Job>(`/api/jobs/${jobId}`), enabled: !!jobId });
  const j = job.data;
  if (!j) return null;
  const main = j.estimates.find((e) => e.label === "Main");
  const cls = ({ isActive }: { isActive: boolean }) => (isActive ? "on" : "");
  return (
    <nav className="jobbar" aria-label="This job">
      <NavLink to={`/jobs/${j.id}`} end className={cls}><ArrowLeft size={16} /><Plate province={j.vehicle.province} no={j.vehicle.plateNo} /><b>{j.jobNo}</b></NavLink>
      {main ? <NavLink to={`/jobs/${j.id}?tab=estimate`} className={() => ""}><FileText size={16} />Claims</NavLink> : null}
      <NavLink to={`/jobs/${j.id}?tab=work`} className={() => ""}><ClipboardCheck size={16} />Work order</NavLink>
      {j.partLines && can(me, "JobsView") ? <NavLink to={`/jobs/${j.id}?tab=parts`} className={() => ""}><ShoppingCart size={16} />Parts</NavLink> : null}
      <NavLink to={`/jobs/${j.id}?tab=costing`} className={() => ""}><Calculator size={16} />Costing</NavLink>
      <NavLink to={`/jobs/${j.id}?tab=photos`} className={() => ""}><Camera size={16} />Files</NavLink>
      {seesMoney(me) && j.jobType !== "Repaint" ? <NavLink to={`/jobs/${j.id}?tab=payments`} className={() => ""}><ReceiptText size={16} />Money</NavLink> : null}
    </nav>
  );
}
