import { useContext, useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Link, Navigate, NavLink, Outlet, useLocation, useNavigate, useSearchParams } from "react-router-dom";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import {
  Activity, Bell, ChartColumn, ClipboardList, Coins, FileText, Fingerprint, HandCoins, LayoutGrid, KeyRound, LogOut, MessageSquare, Package,
  Palette, Plus, ReceiptText, Scale, Search, Settings, ShoppingCart, SquareKanban, Users, Wallet, Wrench, Zap,

} from "lucide-react";
import { api, ApiError } from "./api";
import type { HomeView, Me } from "./types";
import { Avatar, Field, MeContext, Modal, ROLE, Toasts, can, toast } from "./ui";

export const APP_VERSION = "1.7";

export function App() {
  const qc = useQueryClient();
  const me = useQuery({ queryKey: ["me"], queryFn: () => api.get<Me>("/api/me"), retry: false, staleTime: 60_000 });
  const loc = useLocation();

  useEffect(() => {
    const onOut = () => qc.setQueryData(["me"], null);
    window.addEventListener("vw:signed-out", onOut);
    return () => window.removeEventListener("vw:signed-out", onOut);
  }, [qc]);

  if (me.isLoading) return <div className="loading">Loading...</div>;
  if (me.error instanceof ApiError && me.error.code === "unknown_garage")
    return <div className="empty">This address is not set up for a garage.</div>;
  if (!me.data) return <Navigate to={`/sign-in?next=${encodeURIComponent(loc.pathname + loc.search)}`} replace />;

  return (
    <MeContext.Provider value={me.data}>
      <div className="app">
        <Rail me={me.data} />
        <main>
          <TopBar me={me.data} />
          <div className="page"><Outlet /></div>
        </main>
        <BottomNav me={me.data} />
      </div>
      <Toasts />
    </MeContext.Provider>
  );
}

export function useHome(enabled = true) {
  return useQuery({ queryKey: ["home"], queryFn: () => api.get<HomeView>("/api/home"), enabled, refetchInterval: 60_000, staleTime: 20_000 });
}

/** Shortcuts to the things people do most, shown on the home page and in the top bar menu. */
export function quickLinks(me: Me): { to: string; label: string; icon: ReactNode }[] {
  const all: [boolean, string, string, ReactNode][] = [
    [can(me, "JobsCreate"), "/jobs/new", "New job", <Plus size={19} key="n" />],
    [true, "/jobs", "Job cards", <ClipboardList size={19} key="j" />],
    [me.role !== "Technician", "/customers", "Customers", <Users size={19} key="c" />],
    [true, "/workshop", "Workshop", <SquareKanban size={19} key="w" />],
    [me.role !== "Technician", "/purchasing", "Buy parts", <ShoppingCart size={19} key="p" />],
    [me.role !== "Technician", "/stores", "Stores", <Package size={19} key="s" />],
    [can(me, "InvoicesCreate") || can(me, "ReceiptsRecord"), "/invoices", "Invoices", <ReceiptText size={19} key="i" />],
    [can(me, "ExpensesRecord"), "/expenses", "Record expense", <HandCoins size={19} key="e" />],
    [can(me, "ProfitView"), "/finance", "Finance", <ChartColumn size={19} key="f" />],
  ];
  return all.filter(([show]) => show).map(([, to, label, icon]) => ({ to, label, icon }));
}

export function QuickBar() {
  const me = useContext(MeContext)!;
  return <nav className="quickbar" aria-label="Quick access">{quickLinks(me).map((q) => <Link key={q.to} to={q.to}>{q.icon}<span>{q.label}</span></Link>)}</nav>;
}

function QuickMenu({ me }: { me: Me }) {
  const [open, setOpen] = useState(false);
  const ref = useOutside(open, () => setOpen(false));
  return (
    <div className="pop" ref={ref}>
      <button className="iconbtn" aria-label="Quick access" aria-expanded={open} onClick={() => setOpen(!open)}><Zap size={18} /></button>
      {open ? <div className="menu quickmenu" role="menu" aria-label="Quick access">
        {quickLinks(me).map((q) => <Link key={q.to} to={q.to} role="menuitem" onClick={() => setOpen(false)}>{q.icon}<span>{q.label}</span></Link>)}
      </div> : null}
    </div>
  );
}

type Item = { to: string; label: string; icon: ReactNode; show?: boolean; soon?: boolean; count?: number; end?: boolean };

function Rail({ me }: { me: Me }) {
  const tech = me.role === "Technician";
  const home = useHome(!tech);
  const h = home.data;
  const groups: [string, Item[]][] = [
    ["Work", [
      { to: tech ? "/my" : "/", label: tech ? "My jobs" : "Home", icon: <LayoutGrid size={19} />, end: true },
      { to: "/jobs", label: "Job cards", icon: <ClipboardList size={19} />, count: h?.openJobs },
      { to: "/customers", label: "Customers", icon: <Users size={19} />, show: !tech },
      { to: "/estimates", label: "Estimates", icon: <FileText size={19} />, show: !tech, count: h?.stages.WithAssessor },
      { to: "/workshop", label: "Workshop", icon: <SquareKanban size={19} /> },
    ]],
    ["Parts and stores", [
      { to: "/purchasing", label: "Purchasing", icon: <ShoppingCart size={19} />, show: !tech },
      { to: "/stores", label: "Stores", icon: <Package size={19} />, show: !tech },
      { to: "/paint", label: "Paint mixing", icon: <Palette size={19} />, show: !tech },
    ]],
    ["Money", [
      { to: "/invoices", label: "Invoices", icon: <ReceiptText size={19} />, show: can(me, "InvoicesCreate") || can(me, "ReceiptsRecord") || can(me, "MoneyView") },
      { to: "/expenses", label: "Expenses", icon: <HandCoins size={19} />, show: can(me, "MoneyView") },
      { to: "/petty-cash", label: "Petty cash", icon: <Coins size={19} />, show: can(me, "PettyCash") || can(me, "ExpensesRecord") },
      { to: "/outstanding", label: "Outstanding", icon: <Scale size={19} />, show: can(me, "MoneyView") },
      { to: "/accounts", label: "Accounts", icon: <Wallet size={19} />, show: can(me, "MoneyView") },
      { to: "/finance", label: "Finance", icon: <ChartColumn size={19} />, show: can(me, "ProfitView") },
    ]],
    ["People", [
      { to: "/staff", label: "Staff and payroll", icon: <Fingerprint size={19} />, show: can(me, "EmployeesManage") || can(me, "JobAmountsSet") },
    ]],
    ["Manage", [
      { to: "/live", label: "Live board", icon: <Activity size={19} />, show: can(me, "LiveBoardView") },
      { to: "/sms", label: "SMS", icon: <MessageSquare size={19} />, soon: true, show: can(me, "SettingsManage") },
      { to: "/settings", label: "Settings", icon: <Settings size={19} />, show: can(me, "SettingsManage") || can(me, "InsurersManage") || can(me, "UsersManage") },
    ]],
  ];
  return (
    <aside className="rail">
      <div className="brand">
        <BrandLogo fallback={me.garageName} />
        <small>Workshop Desk</small>
      </div>
      <nav>
        {groups.map(([name, items]) => {
          const visible = items.filter((i) => i.show !== false);
          if (visible.length === 0) return null;
          return (
            <div key={name}>
              <div className="grp">{name}</div>
              {visible.map((i) => i.soon ? (
                <span key={i.to} className="soon" title="Comes in a later update of Phase 1">{i.icon}{i.label}<em>Soon</em></span>
              ) : (
                <NavLink key={i.to} to={i.to} end={i.end} className={({ isActive }) => (isActive ? "on" : "")}>
                  {i.icon}{i.label}{i.count ? <span className="n">{i.count}</span> : null}
                </NavLink>
              ))}
            </div>
          );
        })}
      </nav>
      <div className="foot"><img className="vk-mark" src="/brand/velkora-mark-white.svg" alt="" /><span><b>Velkora Systems</b> &nbsp;v{APP_VERSION}</span></div>
    </aside>
  );
}

function BottomNav({ me }: { me: Me }) {
  const tech = me.role === "Technician";
  const items: Item[] = tech
    ? [{ to: "/my", label: "My jobs", icon: <ClipboardList size={20} /> }, { to: "/workshop", label: "Workshop", icon: <SquareKanban size={20} /> }]
    : [
        { to: "/", label: "Today", icon: <LayoutGrid size={20} />, end: true },
        { to: "/jobs", label: "Jobs", icon: <ClipboardList size={20} /> },
        { to: "/workshop", label: "Workshop", icon: <Wrench size={20} /> },
        ...(can(me, "LiveBoardView") ? [{ to: "/live", label: "Live", icon: <Activity size={20} /> }] : []),
      ];
  return (
    <nav className="bottom">
      {items.map((i) => <NavLink key={i.to} to={i.to} end={i.end} className={({ isActive }) => (isActive ? "on" : "")}>{i.icon}{i.label}</NavLink>)}
    </nav>
  );
}

function TopBar({ me }: { me: Me }) {
  const nav = useNavigate();
  const loc = useLocation();
  const [q, setQ] = useState("");
  const input = useRef<HTMLInputElement>(null);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") { e.preventDefault(); input.current?.focus(); input.current?.select(); }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    nav(`/jobs?q=${encodeURIComponent(q.trim())}`);
  };
  return (
    <header className="top">
      <div className="mtitle"><b>{me.garageName}</b><span>{me.displayName}, {ROLE[me.role].toLowerCase()}</span></div>
      <form className="search" onSubmit={submit}>
        <Search size={17} />
        <input ref={input} value={q} onChange={(e) => setQ(e.target.value)} placeholder="Search plate, job number or customer" aria-label="Search" />
        <kbd>Ctrl K</kbd>
      </form>
      <div className="sp" />
      {can(me, "JobsCreate") && loc.pathname !== "/jobs/new" ? <button className="btn pri newjob" onClick={() => nav("/jobs/new")}><Plus size={17} />New job</button> : null}
      <QuickMenu me={me} />
      {me.role !== "Technician" ? <BellMenu /> : null}
      <UserMenu me={me} />
    </header>
  );
}

function useOutside(open: boolean, close: () => void) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => { if (ref.current && !ref.current.contains(e.target as Node)) close(); };
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") close(); };
    document.addEventListener("mousedown", onDown);
    document.addEventListener("keydown", onKey);
    return () => { document.removeEventListener("mousedown", onDown); document.removeEventListener("keydown", onKey); };
  }, [open, close]);
  return ref;
}

function BellMenu() {
  const [open, setOpen] = useState(false);
  const ref = useOutside(open, () => setOpen(false));
  const home = useHome();
  const items = home.data?.attention ?? [];
  return (
    <div className="pop" ref={ref}>
      <button className="iconbtn" aria-label={`Needs your attention, ${items.length}`} aria-expanded={open} onClick={() => setOpen(!open)}>
        <Bell size={18} />{items.length > 0 ? <span className="dot" /> : null}
      </button>
      {open ? (
        <div className="menu wide" role="dialog" aria-label="Needs your attention">
          <div className="menu-hd">Needs your attention <span className="muted">{items.length}</span></div>
          {items.length === 0 ? <div className="empty" style={{ padding: 18 }}>Nothing needs you right now.</div> : items.map((a, i) => (
            <Link key={i} to={a.link ?? "/"} className="menu-item" onClick={() => setOpen(false)}>
              <b>{a.title}</b><span>{a.detail}</span>
            </Link>
          ))}
        </div>
      ) : null}
    </div>
  );
}

function UserMenu({ me }: { me: Me }) {
  const qc = useQueryClient();
  const [open, setOpen] = useState(false);
  const [pw, setPw] = useState(false);
  const ref = useOutside(open, () => setOpen(false));
  const signOut = async () => {
    await api.post("/api/auth/sign-out").catch(() => undefined);
    qc.clear();
    // A full page load, so nothing from this person's session stays in memory.
    window.location.replace("/sign-in");
  };
  return (
    <div className="pop" ref={ref}>
      <button className="me" aria-expanded={open} onClick={() => setOpen(!open)}>
        <Avatar name={me.displayName} size={38} /><div><b>{me.displayName}</b><span>{ROLE[me.role]}</span></div>
      </button>
      {open ? (
        <div className="menu" role="menu">
          <button className="menu-item row" role="menuitem" onClick={() => { setOpen(false); setPw(true); }}><KeyRound size={16} />Change my password</button>
          <button className="menu-item row" role="menuitem" onClick={signOut}><LogOut size={16} />Sign out</button>
        </div>
      ) : null}
      {pw ? <OwnPassword onClose={() => setPw(false)} /> : null}
    </div>
  );
}

function OwnPassword({ onClose }: { onClose: () => void }) {
  const [f, setF] = useState({ current: "", password: "", again: "" });
  const [err, setErr] = useState<ApiError | null>(null);
  const [busy, setBusy] = useState(false);
  const save = async (e: FormEvent) => {
    e.preventDefault();
    if (f.password !== f.again) { setErr(new ApiError(400, "invalid", "The two new passwords are not the same.", "again")); return; }
    setBusy(true);
    try { await api.post("/api/me/password", { current: f.current, password: f.password }); toast("g", "Password changed. Other devices are signed out."); onClose(); }
    catch (x) { setErr(x as ApiError); } finally { setBusy(false); }
  };
  return (
    <Modal title="Change my password" onClose={onClose} width={420}>
      <form style={{ display: "grid", gap: 12 }} onSubmit={save}>
        <Field label="Current password" error={err?.field === "current" ? err.message : null}><input className="inp nocaps" type="password" autoComplete="current-password" autoFocus value={f.current} onChange={(e) => setF({ ...f, current: e.target.value })} /></Field>
        <Field label="New password" error={err?.field === "password" ? err.message : null}><input className="inp nocaps" type="password" autoComplete="new-password" value={f.password} onChange={(e) => setF({ ...f, password: e.target.value })} /></Field>
        <Field label="New password again" error={err?.field === "again" ? err.message : null}><input className="inp nocaps" type="password" autoComplete="new-password" value={f.again} onChange={(e) => setF({ ...f, again: e.target.value })} /></Field>
        <div className="muted sm">At least 10 characters. Three or four unrelated words are easy to remember and hard to guess.</div>
        {err && !["current", "password", "again"].includes(err.field ?? "") ? <div className="note r">{err.message}</div> : null}
        <div className="row"><span style={{ flex: 1 }} /><button type="button" className="btn" onClick={onClose}>Cancel</button><button className="btn pri" disabled={busy || !f.current || !f.password}>Change password</button></div>
      </form>
    </Modal>
  );
}

type GarageInfo = { name: string; signInTagline: string; signInServices: string };

/** The sign in page, as shown in the proposal: the garage's own look on the left, the form on the right. */
export function SignInPage() {
  const qc = useQueryClient();
  const nav = useNavigate();
  const [params] = useSearchParams();
  const next = params.get("next");
  const target = next && next.startsWith("/") && !next.startsWith("//") && !next.startsWith("/sign-in") ? next : "/";
  const me = useQuery({ queryKey: ["me"], queryFn: () => api.get<Me>("/api/me"), retry: false, staleTime: 60_000 });
  const garage = useQuery({ queryKey: ["garage"], queryFn: () => api.get<GarageInfo>("/api/garage"), retry: false });
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [keep, setKeep] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  if (me.data) return <Navigate to={target} replace />;
  if (garage.error instanceof ApiError && garage.error.code === "unknown_garage") return <div className="empty">This address is not set up for a garage.</div>;
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.post("/api/auth/sign-in", { username, password, keepSignedIn: keep });
      qc.clear();
      await qc.fetchQuery({ queryKey: ["me"], queryFn: () => api.get<Me>("/api/me") });
      nav(target, { replace: true });
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Could not sign in. Check the connection and try again.");
      setBusy(false);
    }
  };
  const g = garage.data;
  const services = (g?.signInServices ?? "").split(",").map((x) => x.trim()).filter(Boolean);
  return (
    <div className="login">
      <div className="login-l">
        <BrandLogo fallback={g?.name ?? "Workshop Desk"} big />
        {g?.signInTagline ? <div className="login-tg">{g.signInTagline}</div> : null}
        {services.length ? <div className="login-sv">{services.map((x) => <span key={x}>{x}</span>)}</div> : null}
      </div>
      <div className="login-r">
        <form className="nocaps" onSubmit={submit} noValidate>
          <h1>Welcome back</h1>
          <p className="muted">Sign in to {g?.name ?? "the"} Workshop Desk</p>
          <div className="field"><label htmlFor="u">Username</label>
            <input id="u" className="inp" autoComplete="username" autoCapitalize="none" spellCheck={false} value={username} onChange={(e) => setUsername(e.target.value)} autoFocus /></div>
          <div className="field"><label htmlFor="p">Password</label>
            <input id="p" className="inp" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} /></div>
          <label className="login-keep"><input type="checkbox" checked={keep} onChange={(e) => setKeep(e.target.checked)} />Keep me signed in on this device</label>
          {error ? <div className="note r" role="alert">{error}</div> : null}
          <button className="btn pri big" disabled={busy || !username || !password}>{busy ? "Signing in..." : "Sign in"}</button>
          <div className="login-foot"><span>Powered by</span><img src="/brand/velkora-logo-horizontal.svg" alt="Velkora Systems" /><span>070 204 0011</span></div>
        </form>
      </div>
    </div>
  );
}

/**
 * The garage logo on the dark menu and the dark side of the sign in page. It uses the white lettering version when the
 * garage has added one, otherwise the normal logo on a white card. Falls back to the garage name when there is no logo.
 */
function BrandLogo({ fallback, big }: { fallback: string; big?: boolean }) {
  const [src, setSrc] = useState("/api/garage/logo?slot=4");
  if (!src) return <div className={big ? "login-name" : "brandname"}>{fallback}</div>;
  const card = src.endsWith("slot=4") ? "" : " card";
  return <img className={(big ? "login-logo" : "brandlogo") + card} src={src} alt={fallback}
    onError={() => setSrc(src.endsWith("slot=4") ? "/api/garage/logo" : "")} />;
}
