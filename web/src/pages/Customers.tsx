import { useState } from "react";
import { SuggestInput } from "../Suggest";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Pencil, Plus } from "lucide-react";
import { api, ApiError } from "../api";
import type { CustomerDetail, CustomerRow } from "../types";
import { BODY, Chip, Crumbs, Field, JOB_TYPE, Modal, Plate, STATUS, can, fmt, fmtDate, toast, useMe } from "../ui";

export function CustomersPage() {
  const nav = useNavigate();
  const [params, setParams] = useSearchParams();
  const q = params.get("q") ?? "";
  const [text, setText] = useState(q);
  const list = useQuery({
    queryKey: ["customer-list", q],
    queryFn: () => api.get<CustomerRow[]>(`/api/customer-list?q=${encodeURIComponent(q)}`),
    placeholderData: keepPreviousData,
  });
  return (
    <>
      <div className="ph"><div><Crumbs items={[["Home", "/"], ["Customers"]]} /><h1>Customers</h1>
        <p>Every customer with all the vehicles they have brought in. Open one to see their jobs and bills.</p></div>
        <div className="acts">
          <form className="row" onSubmit={(e) => { e.preventDefault(); setParams(text.trim() ? { q: text.trim() } : {}); }}>
            <input className="inp" style={{ width: 280 }} value={text} onChange={(e) => setText(e.target.value)} placeholder="Name, phone or vehicle number" aria-label="Search customers" />
            <button className="btn">Search</button>
          </form>
        </div></div>
      <div className="panel">
        {list.isLoading ? <div className="loading">Loading...</div> : list.error ? <div className="note r">{(list.error as Error).message}</div> :
          list.data!.length === 0 ? <div className="empty">{q ? "No customer matches that search." : "No customers yet. They are added when a job is opened."}</div> : (
            <table className="t">
              <thead><tr><th>Customer</th><th>Phone</th><th className="r">Vehicles</th><th className="r">Jobs</th><th>Last visit</th><th className="r">Owes</th></tr></thead>
              <tbody>
                {list.data!.map((c) => (
                  <tr key={c.id} className="click" onClick={() => nav(`/customers/${c.id}`)}>
                    <td><b>{c.name}</b>{c.address ? <div className="muted" style={{ fontSize: 12.3 }}>{c.address}</div> : null}</td>
                    <td>{c.phone}</td>
                    <td className="r">{c.vehicles}</td>
                    <td className="r">{c.jobs}</td>
                    <td className="muted">{fmtDate(c.lastVisit)}</td>
                    <td className="r">{c.owes > 0 ? <b>{fmt(c.owes)}</b> : <span className="muted">0</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </div>
      {list.data && list.data.length >= 200 ? <p className="muted">Showing the 200 most recent. Search to narrow the list.</p> : null}
    </>
  );
}

export function CustomerPage() {
  const { id } = useParams();
  const me = useMe();
  const nav = useNavigate();
  const [editing, setEditing] = useState(false);
  const c = useQuery({ queryKey: ["customer", id], queryFn: () => api.get<CustomerDetail>(`/api/customers/${id}`) });
  if (c.isLoading) return <div className="loading">Loading...</div>;
  if (c.error || !c.data) return <div className="note r">{(c.error as Error)?.message ?? "Customer not found."}</div>;
  const x = c.data;
  return (
    <>
      <div className="ph"><div><Crumbs items={[["Customers", "/customers"], [x.name]]} /><h1>{x.name}</h1>
        <p>{x.phone}{x.address ? `, ${x.address}` : ""}. Customer since {fmtDate(x.createdAt)}.</p></div>
        <div className="acts">
          {can(me, "JobsEdit") ? <button className="btn" onClick={() => setEditing(true)}><Pencil size={16} />Edit details</button> : null}
          {can(me, "JobsCreate") ? <button className="btn pri" onClick={() => nav(`/jobs/new?customer=${x.id}`)}><Plus size={16} />New job, another vehicle</button> : null}
        </div></div>
      <div className="grid kpis">
        <div className="panel kpi"><div className="lab">Vehicles</div><div className="val">{x.vehicles.length}</div></div>
        <div className="panel kpi"><div className="lab">Jobs</div><div className="val">{x.jobs.length}</div></div>
        <div className="panel kpi"><div className="lab">Billed to this customer</div><div className="val">{fmt(x.billed)}</div></div>
        <div className="panel kpi"><div className="lab">Still owes</div><div className="val" style={{ color: x.owes > 0 ? "var(--red)" : undefined }}>{fmt(x.owes)}</div></div>
      </div>

      <div className="panel">
        <div className="hd"><h3>Vehicles</h3></div>
        <table className="t">
          <thead><tr><th>Vehicle</th><th>Make and model</th><th className="r">Jobs</th><th>Last visit</th><th /></tr></thead>
          <tbody>
            {x.vehicles.map((v) => (
              <tr key={v.id}>
                <td><Plate province={v.province} no={v.plateNo} /></td>
                <td>{v.make} {v.model} <span className="muted">({BODY[v.bodyType]})</span></td>
                <td className="r">{v.jobs}</td>
                <td className="muted">{fmtDate(v.lastVisit)}</td>
                <td className="r">{can(me, "JobsCreate") ? <Link className="btn sm" to={`/jobs/new?customer=${x.id}&plate=${encodeURIComponent(v.plateNo)}`}>New job</Link> : null}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div className="panel">
        <div className="hd"><h3>Jobs</h3></div>
        {x.jobs.length === 0 ? <div className="empty">No jobs yet.</div> : (
          <table className="t">
            <thead><tr><th>Job</th><th>Vehicle</th><th>Type</th><th>Insurer</th><th>Vehicle in</th><th>Status</th></tr></thead>
            <tbody>
              {x.jobs.map((j) => (
                <tr key={j.id} className="click" onClick={() => nav(`/jobs/${j.id}`)}>
                  <td><b>{j.jobNo}</b></td>
                  <td><Plate province={j.province} no={j.plateNo} /></td>
                  <td>{JOB_TYPE[j.jobType]}</td>
                  <td>{j.insurer ?? <span className="muted">Personal</span>}</td>
                  <td className="muted">{fmtDate(j.vehicleInAt)}</td>
                  <td><Chip kind={STATUS[j.status][1]}>{STATUS[j.status][0]}</Chip></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {x.bills.length > 0 ? (
        <div className="panel">
          <div className="hd"><h3>Bills to this customer</h3></div>
          <table className="t">
            <thead><tr><th>Invoice</th><th>Date</th><th>Job</th><th className="r">Total</th><th className="r">Balance</th></tr></thead>
            <tbody>
              {x.bills.map((b) => (
                <tr key={b.id} className="click" onClick={() => nav(`/invoices/${b.id}`)}>
                  <td><b>{b.number}</b></td><td className="muted">{fmtDate(b.date)}</td><td>{b.jobNo}</td>
                  <td className="r">{fmt(b.total)}</td><td className="r">{b.balance > 0 ? <b>{fmt(b.balance)}</b> : <span className="muted">Paid</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}
      {editing ? <EditCustomer c={x} onClose={() => setEditing(false)} /> : null}
    </>
  );
}

function EditCustomer({ c, onClose }: { c: CustomerDetail; onClose: () => void }) {
  const qc = useQueryClient();
  const [name, setName] = useState(c.name);
  const [phone, setPhone] = useState(c.phone);
  const [address, setAddress] = useState(c.address);
  const [err, setErr] = useState<{ field: string | null; message: string } | null>(null);
  const save = useMutation({
    mutationFn: () => api.put(`/api/customers/${c.id}`, { name, phone, address, version: c.version }),
    onSuccess: () => {
      toast("g", "Customer details saved.");
      qc.invalidateQueries({ queryKey: ["customer", String(c.id)] });
      qc.invalidateQueries({ queryKey: ["customer-list"] });
      onClose();
    },
    onError: (e) => setErr(e instanceof ApiError ? { field: e.field, message: e.message } : { field: null, message: "Could not save." }),
  });
  const fe = (f: string) => (err?.field === f ? err.message : null);
  return (
    <Modal title="Edit customer" onClose={onClose}>
      <div style={{ display: "grid", gap: 12 }}>
        {err && !err.field ? <div className="note r">{err.message}</div> : null}
        <Field label="Name" error={fe("name")}><input className="inp" value={name} onChange={(e) => setName(e.target.value)} /></Field>
        <Field label="Phone" error={fe("phone")}><input className="inp" value={phone} inputMode="tel" onChange={(e) => setPhone(e.target.value)} /></Field>
        <Field label="Address" error={fe("address")}><SuggestInput field="customer.address" className="inp" value={address} onChange={setAddress} /></Field>
        <div className="row" style={{ justifyContent: "flex-end" }}>
          <button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn pri" disabled={save.isPending} onClick={() => save.mutate()}>{save.isPending ? "Saving..." : "Save"}</button>
        </div>
      </div>
    </Modal>
  );
}
