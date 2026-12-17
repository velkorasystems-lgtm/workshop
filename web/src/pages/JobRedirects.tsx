import { useQuery } from "@tanstack/react-query";
import { Navigate, useParams } from "react-router-dom";
import { api } from "../api";
import type { Estimate } from "../types";

// The estimate, parts, work order and costing screens now open inside the job page. Old links land on the right tab.

export function EstimateRedirect() {
  const { id } = useParams();
  const est = useQuery({ queryKey: ["estimate", id], queryFn: () => api.get<Estimate>(`/api/estimates/${id}`) });
  if (est.error) return <div className="note r">{(est.error as Error).message}</div>;
  if (!est.data) return <div className="loading">Loading...</div>;
  return <Navigate to={`/jobs/${est.data.jobId}?tab=estimate&est=${est.data.id}`} replace />;
}

export function JobTabRedirect({ tab, param = "id" }: { tab: string; param?: string }) {
  const p = useParams();
  return <Navigate to={`/jobs/${p[param]}?tab=${tab}`} replace />;
}
