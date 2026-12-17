#!/usr/bin/env node
// Fills an empty garage with made-up demo data so every screen has something to show.
//
// It signs in as the owner and uses the same API as the web app, so every record goes through the normal
// rules, permissions, ledger and audit log. Nothing is written to the database directly.
//
// Use it on a separate demo garage, never on a garage with real records. It stops if the garage already has jobs.
//
//   node tools/demo-data.mjs --host demo.localhost --password "the owner's password"
//
// Options: --host (required), --port 5080, --server 127.0.0.1, --user owner, --password (or VW_OWNER_PASSWORD),
//          --logo path/to/logo.png (optional, the garage logo for the menu, sign in page and printouts).
//          --brand path/to/folder (optional, a folder with logo.png, logo-dark.png for the menu, letterhead-top.png, letterhead-bottom.png and autozone-logo.png for parts quotations).
// Needs Node 22 or later and the app running.

import http from "node:http";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const args = process.argv.slice(2);
const opt = (name, fallback) => { const i = args.indexOf(`--${name}`); return i >= 0 && i + 1 < args.length ? args[i + 1] : fallback; };
const HOST = opt("host");
const PORT = Number(opt("port", "5080"));
const SERVER = opt("server", "127.0.0.1");
const USER = opt("user", "owner");
const PASSWORD = opt("password", process.env.VW_OWNER_PASSWORD);
const LOGO = opt("logo");
const BRAND = opt("brand");
const STAFF_PASSWORD = "Demo#2026desk";
if (!HOST || !PASSWORD) {
  console.error('Usage: node tools/demo-data.mjs --host demo.localhost --password "owner password"');
  process.exit(1);
}

// ---------------------------------------------------------------- talking to the app
let cookie = "";
function send(method, url, body, contentType) {
  return new Promise((resolve, reject) => {
    const headers = { Host: `${HOST}:${PORT}`, Origin: `http://${HOST}:${PORT}`, "X-Velkora-Request": "1", Accept: "application/json" };
    if (cookie) headers.Cookie = cookie;
    let payload;
    if (body !== undefined) {
      payload = Buffer.isBuffer(body) ? body : Buffer.from(JSON.stringify(body));
      headers["Content-Type"] = contentType ?? "application/json";
      headers["Content-Length"] = payload.length;
    }
    const req = http.request({ host: SERVER, port: PORT, path: url, method, headers }, (res) => {
      const chunks = [];
      res.on("data", (c) => chunks.push(c));
      res.on("end", () => {
        const set = res.headers["set-cookie"];
        if (set?.length) cookie = set[0].split(";")[0];
        const text = Buffer.concat(chunks).toString("utf8");
        let data = null;
        try { data = text ? JSON.parse(text) : null; } catch { data = text; }
        if (res.statusCode >= 400) {
          const msg = data?.error?.message ?? text;
          return reject(new Error(`${method} ${url} answered ${res.statusCode}: ${msg}`));
        }
        resolve(data);
      });
    });
    req.on("error", (e) => reject(new Error(`Could not reach the app at http://${SERVER}:${PORT} (${e.message}). Is it running?`)));
    if (payload) req.write(payload);
    req.end();
  });
}
const get = (u) => send("GET", u);
const post = (u, b = {}) => send("POST", u, b);
const put = (u, b) => send("PUT", u, b);

function upload(url, fileName, bytes, mime) {
  const boundary = `----vwdemo${Date.now()}`;
  const head = Buffer.from(`--${boundary}\r\nContent-Disposition: form-data; name="file"; filename="${fileName}"\r\nContent-Type: ${mime}\r\n\r\n`);
  const tail = Buffer.from(`\r\n--${boundary}--\r\n`);
  return send("POST", url, Buffer.concat([head, bytes, tail]), `multipart/form-data; boundary=${boundary}`);
}

// ---------------------------------------------------------------- dates (Sri Lanka time)
const LK = 5.5 * 3600e3;
const dayIso = (offsetDays) => new Date(Date.now() + LK + offsetDays * 864e5).toISOString().slice(0, 10);
const today = dayIso(0);
const ago = (d) => dayIso(-d);
const ahead = (d) => dayIso(d);
// Never later than now, so the demo also loads early in the morning.
const inAt = (daysAgo, hour = 9) => {
  const t = new Date(`${ago(daysAgo)}T${String(hour).padStart(2, "0")}:15:00+05:30`);
  return (t > new Date() ? new Date(Date.now() - 60_000) : t).toISOString();
};

let step = 0;
const say = (t) => console.log(`${String(++step).padStart(2, " ")}. ${t}`);

// ---------------------------------------------------------------- start
await post("/api/auth/sign-in", { username: USER, password: PASSWORD });
const me = await get("/api/me");
if (me.role !== "Owner") throw new Error("Sign in with the owner's login. Demo data needs every permission.");
const existing = await get("/api/jobs?size=1");
if (existing.total > 0) {
  console.error(`This garage already has ${existing.total} jobs. Demo data only goes into an empty garage, so real records are never mixed with made-up ones.`);
  console.error("Make a separate demo garage with tenant-add (see the README) and run this against it.");
  process.exit(2);
}
console.log(`Loading demo data into ${HOST} as ${me.displayName}...`);

// ---------------------------------------------------------------- garage settings
const profile = await get("/api/settings/profile");
await put("/api/settings/profile", {
  ...profile,
  address: profile.address || "No. 187/10, Main Street, Homagama",
  phones: profile.phones || "011 285 0000 | 077 000 0000",
  email: profile.email || "office@example.lk",
  signInTagline: profile.signInTagline || "Restore | Repair | Refine",
  signInServices: profile.signInServices || "Accident repairs, Painting, Mechanical, Insurance claims",
  // Made-up bank account and signatory for the letters to insurers.
  bankAccountName: profile.bankAccountName || profile.name, bankAccountNo: profile.bankAccountNo || "0000 123 456",
  bankName: profile.bankName || "Commercial Bank", bankBranch: profile.bankBranch || "Homagama",
  letterSignatory: profile.letterSignatory || "S. Jayawardena", letterSignatoryTitle: profile.letterSignatoryTitle || "Proprietor",
  // The garage's own running number carries on: GAL/INS/1240, GAL/PER/1241 and so on.
  jobNoPrefix: "GAL", nextJobNo: Math.max(profile.nextJobNo, 1240), pettyCashFloat: 10000,
  // Parts quotations go to the insurer in the parts dealer's name, carrying on from his quotation book.
  quoteName: "Auto Zone Lanka", quotePhone: "076 666 3050", quoteAddress: "186/A, Kandy Rd, Aluthgama, Bogamuwa, Yakkala, Sri Lanka",
  quoteEmail: "autozonelankasl@gmail.com", quoteRegNo: "WK14447", quoteFooter: "Importers and dealers in brand new and used Japanese spare parts and auto accessories",
  nextQuoteNo: Math.max(profile.nextQuoteNo ?? 1, 4019),
  // Technicians don't sign in at this garage, and the finished car is photographed before it is invoiced.
  technicianLogins: false, finishPhotosBeforeInvoice: true,
});
// Painter rates per panel, full paint and touch-up. Glass and lamps are not painted, so they have no rate.
const rateFor = { bonnet: [3500, 1500], roof: [3500, 1500], boot: [3200, 1400], fbumper: [3000, 1200], rbumper: [3000, 1200], fender: [2500, 1000],
  fdoor: [2800, 1100], rdoor: [2800, 1100], quarter: [3000, 1200], apillar: [1200, 600], bpillar: [1200, 600], cpillar: [1500, 700], grille: [1000, 500], spoiler: [1800, 800] };
await put("/api/settings/panel-rates", (await get("/api/settings/panel-rates")).map((r) => ({ ...r, paintRate: rateFor[r.panelType]?.[0] ?? 0, touchUpRate: rateFor[r.panelType]?.[1] ?? 0 })));
if (LOGO) await put("/api/settings/logo", { base64: fs.readFileSync(LOGO).toString("base64") });
if (BRAND) {
  // Slot 1 is the logo, 2 and 3 the top and bottom of the letterhead that printouts use, 4 the white lettering logo for the menu.
  for (const [slot, file] of [[1, "logo.png"], [2, "letterhead-top.png"], [3, "letterhead-bottom.png"], [4, "logo-dark.png"], [5, "autozone-logo.png"]]) {
    const f = path.join(BRAND, file);
    if (fs.existsSync(f)) await put("/api/settings/logo", { base64: fs.readFileSync(f).toString("base64"), slot });
  }
}
say("Garage details, sign in page wording and painter rates");

// Owner's money into the business, so cash and bank start above zero.
await post("/api/cash-moves", { kind: "OwnerIn", date: ago(14), amount: 450000, note: "Opening money for the demo" });
await post("/api/cash-moves", { kind: "CashToBank", date: ago(14), amount: 300000, note: "Deposited" });
// Petty cash: a float of 10,000 taken from cash in hand.
await post("/api/cash-moves", { kind: "CashToPetty", date: ago(14), amount: 10000, note: "" });
say("Opening cash and bank");

for (const name of ["Sri Lanka Insurance", "Ceylinco General Insurance", "HNB General Insurance", "Fairfirst Insurance", "Allianz Insurance Lanka", "LOLC General Insurance"]) {
  await post("/api/insurers", { name }).catch(() => undefined);
}
const insurers = await get("/api/insurers");
const INS = (n) => insurers.find((i) => i.name.startsWith(n)).id;
say("Insurers");

const people = [
  ["Ruwan Silva", "Tinker", "0771234561"], ["Kasun Jayasuriya", "Tinker", "0771234562"], ["Sahan Fernando", "Painter", "0771234563"],
  ["Nimal Perera", "Painter", "0771234564"], ["Dinesh Kumara", "Mechanic", "0771234565"], ["Chamara Bandara", "Helper", "0771234566"],
  ["Nadeesha Wickramasinghe", "Office", "0771234567"],
];
for (const [name, trade, phone] of people) await post("/api/employees", { name, trade, phone, isActive: true });
const staff = await get("/api/employees");
const EMP = (n) => staff.find((e) => e.name === n).id;
say("Workshop staff");

const logins = [
  ["frontdesk", "Nadeesha Wickramasinghe", "FrontDesk", "Nadeesha Wickramasinghe"],
  ["manager", "Priyantha Gamage", "WorkshopManager", null],
  ["purchasing", "Tharindu Weerasinghe", "Purchasing", null],
  ["stores", "Lahiru Senanayake", "StoreKeeper", null],
  ["accounts", "Dilani Rathnayake", "Accounts", null],
  ["advisor", "Sanjeewa Herath", "ServiceAdvisor", null],
  ["admin", "System administrator", "Admin", null],
];
const madeLogins = [];
for (const [username, displayName, role, emp] of logins) {
  try {
    await post("/api/users", { username, displayName, role, password: STAFF_PASSWORD, employeeId: emp ? EMP(emp) : null });
    madeLogins.push([username, role]);
  } catch (e) { console.log(`    login ${username} not added: ${e.message}`); }
}
say("Staff logins");
globalThis.ADVISOR = (await get("/api/people")).find((p) => p.role === "ServiceAdvisor")?.id ?? null;

for (const [name, phone, creditDays] of [["Panchikawatta Auto Spares", "0112345671", 30], ["Maradana Motor Parts", "0112345672", 14], ["Nippon Parts Center", "0112345673", 30], ["Lanka Auto Paints", "0112345674", 30], ["Homagama Hardware", "0112345675", 0], ["Super Tyre Centre", "0112345676", 0]]) {
  await post("/api/suppliers", { name, phone, address: "", creditDays, isActive: true });
}
const shops = await get("/api/suppliers");
const SHOP = (n) => shops.find((s) => s.name === n).id;
say("Shops");

// ---------------------------------------------------------------- stores and paint
const stockItems = [
  ["Rivets 4 mm", "Consumables", "box", 2, 6, 950],
  ["Lacquer (Nippon)", "Paint", "litre", 4, 0, 0], ["Hardener", "Paint", "litre", 2, 0, 0], ["2K thinner", "Paint", "litre", 10, 0, 0], ["Primer surfacer", "Paint", "litre", 4, 0, 0],
  ["Engine oil 0W-20", "Mechanical", "litre", 8, 24, 3100], ["Oil filter, Toyota", "Mechanical", "piece", 5, 12, 1450], ["Brake pads, front, Aqua", "Mechanical", "set", 2, 4, 6800],
];
for (const [name, category, unit, reorder, qty, cost] of stockItems) {
  await post("/api/stock-items", { name, category, unit, reorderLevel: reorder, isActive: true, openingQty: qty || null, openingCost: qty ? cost : null });
}
let items = await get("/api/stock-items");
const ITEM = (n) => items.find((i) => i.name === n).id;
await post("/api/stores/goods-received", { supplierId: SHOP("Lanka Auto Paints"), billNo: "LAP-5521", terms: "Credit", billDate: ago(10), lines: [
  { itemId: ITEM("Lacquer (Nippon)"), quantity: 8, unitCost: 6200 }, { itemId: ITEM("Hardener"), quantity: 4, unitCost: 5400 },
  { itemId: ITEM("2K thinner"), quantity: 20, unitCost: 1150 }, { itemId: ITEM("Primer surfacer"), quantity: 6, unitCost: 4800 },
] });
say("Stock items and a paint shop bill");

// The rows printed on the costing sheet become stores items, so the front desk types only quantities.
await post("/api/settings/cost-sheet-rows/make-stock-items");
const sheetRows = await get("/api/settings/cost-sheet-rows");
items = await get("/api/stock-items");
const price = (label, detail) => {
  if (label === "Sanding papers") return detail.startsWith("3M") ? 140 : 55;
  return { "Cataloy (local)": 1800, "Cataloy (import)": 3200, "Sanding disc": 120, "2K filler": 2600, "Washing thinner": 650, "Masking tape": 450, Papers: 25, Filter: 180,
    "Tack cloth": 150, "Plastic primer": 4800, "Lacquer (Rapid)": 5200, "Cotton waste": 450, "Cutting disc": 160, "Grinding disc": 240, "Flap disc": 380, "Grill bid": 90,
    "Plastic welding staples": 15, "Number plate holders": 350, "Cable tie": 8, "Nut and bolt": 25, Clips: 35, "Double tape": 650, "Body sealant": 2200,
    "Windscreen sealant": 3800, Bulbs: 250, "Brake oil": 1400, Coolant: 1100, "Engine oil": 2900, "Gear box oil": 2600 }[label];
};
// What was already on the shelves on the first day goes in as opening stock with its cost. Two items are left for you to try it.
const toCount = sheetRows.filter((r) => r.kind === "Stock" && r.stockItemId && price(r.label, r.detail) && !items.find((i) => i.id === r.stockItemId)?.qty
  && !["Windscreen sealant", "Gear box oil"].includes(r.label));
await post("/api/stores/opening-stock", { lines: toCount.map((r) => ({
  itemId: r.stockItemId, quantity: ["Sanding papers", "Papers", "Cable tie", "Clips", "Nut and bolt", "Plastic welding staples"].includes(r.label) ? 100 : 12, unitCost: price(r.label, r.detail) })) });
items = await get("/api/stock-items");
const ROW = (label, detail = "") => sheetRows.find((r) => r.label === label && r.detail === detail) ?? (() => { throw new Error(`No sheet row ${label} ${detail}`); })();
say("Costing sheet rows linked to stores items, opening stock counted");

const machine = await post("/api/paint/machines", { name: "Mixing machine 1", chargePerGram: 0.4, isActive: true });
for (const [code, name, price, swatch] of [["B01", "White", 6500, "#F5F4EE"], ["B05", "Yellow oxide", 8900, "#C9A227"], ["B07", "Fine aluminium", 9800, "#B8BCC0"], ["B12", "Jet black", 7200, "#151515"], ["B18", "Binder, clear", 4200, "#EEF2F4"], ["B21", "Pearl white", 14800, "#F2ECE2"]]) {
  await post("/api/paint/bases", { machineId: machine.id, code, name, pricePerKg: price, swatch, refillLevelKg: 1 });
}
const bases = await get(`/api/paint/machines/${machine.id}/bases`);
const kg = { B01: 3, B05: 1.5, B07: 2, B12: 2.5, B18: 5, B21: 1.2 };
await post("/api/stores/goods-received", { supplierId: SHOP("Lanka Auto Paints"), billNo: "LAP-5580", terms: "Credit", billDate: ago(8), lines: bases.map((b) => ({ itemId: b.stockItemId, quantity: kg[b.code] ?? 1, unitCost: Math.round(b.pricePerKg * 0.9) })) });
const here = path.dirname(fileURLToPath(import.meta.url));
await upload(`/api/paint/machines/${machine.id}/import`, "paint-formulas.xlsx", fs.readFileSync(path.join(here, "demo", "paint-formulas.xlsx")), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
say("Paint machine, bases and made-up formulas");

// ---------------------------------------------------------------- helpers for jobs
// A one page PDF standing in for a scanned paper, so the demo shows documents and finished check-ins.
const SCAN = Buffer.from("%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj 3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n");
async function attach(jobId, typeId, name, extra = {}) {
  const b = "----vwdemo" + Math.random().toString(16).slice(2);
  const parts = [["documentTypeId", String(typeId)], ...Object.entries(extra).map(([k, v]) => [k, String(v)])]
    .map(([k, v]) => `--${b}\r\nContent-Disposition: form-data; name="${k}"\r\n\r\n${v}\r\n`).join("");
  const body = Buffer.concat([Buffer.from(parts + `--${b}\r\nContent-Disposition: form-data; name="file"; filename="${name}"\r\nContent-Type: application/pdf\r\n\r\n`), SCAN, Buffer.from(`\r\n--${b}--\r\n`)]);
  return send("POST", `/api/jobs/${jobId}/documents`, body, `multipart/form-data; boundary=${b}`);
}
async function newJob(j) {
  const r = await post("/api/jobs", {
    categories: j.categories ?? [j.type], moreClaims: j.moreClaims ?? [],
    jobType: j.type, customerName: j.customer, customerPhone: j.phone, customerAddress: j.town, province: j.province ?? "WP", plateNo: j.plate,
    make: j.make, model: j.model, bodyType: j.body, insurerId: j.insurer ? INS(j.insurer) : null, claimNo: j.claim ?? "", policyNo: j.policy ?? "",
    accidentDate: j.type === "Insurance" ? ago(j.daysIn + 1) : null, vehicleInAt: inAt(j.daysIn, 8 + (j.daysIn % 4)), mileageIn: j.mileage,
    notes: j.notes ?? "", promisedOn: j.promised != null ? ahead(j.promised) : null, assessorName: j.assessor ?? "",
  });
  // The signed inventory sheet, scanned at check-in. A job marked noSheet is left with its check-in incomplete.
  if (!j.noSheet) await attach(r.id, 2, `inventory-sheet-${j.plate}.pdf`);
  // The service advisor is set on the estimate he writes, not when the job is opened.
  const opened = await get(`/api/jobs/${r.id}`);
  const main = opened.estimates.find((e) => e.label === "Main");
  if (globalThis.ADVISOR && main && !j.noAdvisor) await put(`/api/estimates/${main.id}/advisor`, { advisorId: globalThis.ADVISOR });
  return get(`/api/jobs/${r.id}`);
}
async function addLines(estimateId, lines) {
  let est;
  for (const [section, description, amount, basis] of lines) {
    est = await post(`/api/estimates/${estimateId}/lines`, { lineNo: null, section, description, basis: basis ?? "None", quantity: 1, amount });
  }
  return est;
}
// decisions, keyed by "Section:description" or just the description: { "Repair:Bonnet": amount | ["NN"] | ["OA", amount, percent] | ["G", label] | ["Q"] }, groups: [[label, amount]]
// ["Q"] is a part the assessor marks to be bought, with the price left for after the garage's quotation.
async function assess(estimateId, assessor, visitDaysAgo, decide = {}, groups = []) {
  let est = await post(`/api/estimates/${estimateId}/revisions`, { visitDate: ago(visitDaysAgo), assessorName: assessor, pen: "", notes: "" });
  const rev = est.revisions.find((r) => r.id === est.openRevisionId);
  const decisions = est.lines.map((l) => {
    const d = decide[`${l.section}:${l.description}`] ?? decide[l.description];
    const base = { lineId: l.id, basis: l.basis, movedToSection: null, groupLabel: null, refLineNo: null, customerPercent: null, remark: "" };
    if (d === undefined) return { ...base, code: "Allowed", allowedAmount: l.amount };
    if (typeof d === "number") return { ...base, code: "Allowed", allowedAmount: d };
    if (d[0] === "NN") return { ...base, code: "NotNecessary", allowedAmount: null };
    if (d[0] === "US") return { ...base, code: "UseSame", allowedAmount: null };
    if (d[0] === "OA") return { ...base, code: "OwnersAccount", allowedAmount: d[1], customerPercent: d[2] };
    if (d[0] === "G") return { ...base, code: "Grouped", allowedAmount: null, groupLabel: d[1] };
    if (d[0] === "DR") return { ...base, code: "DismantleReport", allowedAmount: null };
    if (d[0] === "Q") return { ...base, code: "Allowed", allowedAmount: null };
    throw new Error(`Unknown decision for ${l.description}`);
  });
  est = await put(`/api/revisions/${rev.id}`, { version: rev.version, header: { visitDate: ago(visitDaysAgo), assessorName: assessor, pen: "", notes: "" }, decisions, groups: groups.map(([label, allowedAmount]) => ({ label, allowedAmount })) });
  const saved = est.revisions.find((r) => r.id === rev.id);
  // The signed and sealed amended estimate is scanned against this visit before it can be saved.
  await attach(est.jobId, 3, `assessor-sheet-rev${saved.revisionNo}.pdf`, { revisionId: rev.id });
  return post(`/api/revisions/${rev.id}/lock`, { version: saved.version });
}
// A later amendment: starts from the last revision and changes only the lines given, { description: amount | ["NA"] }.
async function amend(estimateId, visitDaysAgo, changes) {
  let est = await post(`/api/estimates/${estimateId}/revisions`, { visitDate: ago(visitDaysAgo), assessorName: "", pen: "", notes: "" });
  const rev = est.revisions.find((r) => r.id === est.openRevisionId);
  const decisions = rev.decisions.map((d) => {
    const l = est.lines.find((x) => x.id === d.lineId);
    const c = changes[l.description];
    if (c === undefined) return d;
    return typeof c === "number" ? { ...d, code: "Allowed", allowedAmount: c } : { ...d, code: "NotApproved", allowedAmount: null };
  });
  est = await put(`/api/revisions/${rev.id}`, { version: rev.version, header: { visitDate: ago(visitDaysAgo), assessorName: "", pen: "", notes: "" }, decisions, groups: rev.groups });
  const saved = est.revisions.find((r) => r.id === rev.id);
  await attach(est.jobId, 3, `amendment-rev${saved.revisionNo}.pdf`, { revisionId: rev.id });
  return post(`/api/revisions/${rev.id}/lock`, { version: saved.version });
}
async function sections(jobId, list) { return (await put(`/api/jobs/${jobId}/work-order/sections`, { sections: list })).sections; }
async function section(jobId, name) { return (await get(`/api/jobs/${jobId}/work-order`)).sections.find((s) => s.section === name); }
// Moves a section step by step to the wanted status, with the team and their shares. Labour amounts go on the costing sheet.
async function work(jobId, name, team, status, _labourOnSheet = null, tickFirst = 0, extra = {}) {
  const order = ["NotStarted", "InProgress", "Done"];
  let s = await section(jobId, name);
  const assignments = team.map(([n, p]) => ({ employeeId: EMP(n), sharePercent: p, amount: null }));
  await put(`/api/work-sections/${s.id}`, { version: s.version, status: s.status, notes: "", jobAmount: null, assignments, ...extra });
  s = await section(jobId, name);
  const ticks = status === "Done" ? s.tasks.length : tickFirst;
  for (const t of s.tasks.slice(0, ticks)) if (!t.done) await post(`/api/work-sections/${s.id}/tasks`, { key: t.key, done: true });
  for (let i = order.indexOf(s.status) + 1; i <= order.indexOf(status); i++) {
    s = await section(jobId, name);
    await put(`/api/work-sections/${s.id}`, { version: s.version, status: order[i], notes: "", jobAmount: null, assignments, ...extra });
  }
}
async function panels(jobId, body, list) {
  const j = await get(`/api/jobs/${jobId}`);
  await put(`/api/jobs/${jobId}/panels`, { version: j.version, bodyType: body, panels: list.map(([panelId, work]) => ({ panelId, work })) });
}
// The garage's quotation for the parts the assessor marked: [description, our price, reference shop].
async function quote(jobId, daysAgo, rows) {
  const p = await get(`/api/jobs/${jobId}/purchasing`);
  const L = (d) => p.parts.find((x) => x.description === d).lineId;
  return post(`/api/jobs/${jobId}/quotations`, { sentOn: ago(daysAgo), notes: "", lines: rows.map(([d, price, shop]) => ({ lineId: L(d), price, referenceShop: shop })) });
}
// The prices the assessor allowed after checking the quotation: [description, allowed, shop he named].
async function assessorPrices(jobId, daysAgo, rows) {
  const p = await get(`/api/jobs/${jobId}/purchasing`);
  const L = (d) => p.parts.find((x) => x.description === d).lineId;
  const phone = { "Panchikawatta Auto Spares": "0112345671", "Maradana Motor Parts": "0112345672", "Nippon Parts Center": "0112345673" };
  const sheet = await attach(jobId, 3, "assessor-price-sheet.pdf");
  return post(`/api/jobs/${jobId}/assessor-prices`, { date: ago(daysAgo), assessorName: null, sheetDocumentId: sheet.id, lines: rows.map(([d, allowed, shop]) => ({ lineId: L(d), allowed, shop, phone: phone[shop] ?? "" })) });
}
async function buyParts(jobId, rows, billDaysAgo) {
  const p = await get(`/api/jobs/${jobId}/purchasing`);
  const L = (d) => p.parts.find((x) => x.description === d).lineId;
  await put(`/api/jobs/${jobId}/purchases`, { billDate: ago(billDaysAgo), rows: rows.map(([d, checked, shop, billNo, terms, cost]) => ({ lineId: L(d), priceCheckedFrom: checked, supplierId: SHOP(shop), billNo, terms, cost })) });
  return get(`/api/jobs/${jobId}/purchasing`);
}
// The stores page lists parts bought for jobs that are not yet received or allocated.
async function receiveParts(jobId, allocate) {
  for (const p of (await get("/api/stores")).parts.filter((x) => x.jobId === jobId)) {
    if (!p.receivedAt) await post(`/api/bill-lines/${p.billLineId}/receive`);
    if (allocate) await post(`/api/bill-lines/${p.billLineId}/allocate`);
  }
}
const formula = async (q) => (await get(`/api/paint/machines/${machine.id}/formulas?q=${encodeURIComponent(q)}`))[0];
// Signs in as another member of staff for a few steps, then back as the owner.
// Each login signs in once; its session is kept, as sign in is rate limited.
const sessions = {};
async function as(username, fn) {
  const owner = cookie;
  cookie = sessions[username] ?? "";
  try {
    if (!cookie) { await post("/api/auth/sign-in", { username, password: STAFF_PASSWORD }); sessions[username] = cookie; }
    return await fn();
  } finally { sessions[username] = cookie; cookie = owner; }
}
// The paper costing sheet: the store keeper marks the quantities on it during the job and types them in after; the workshop manager checks it against the paper and locks it.
// use: [[label, detail, qty]] for printed rows, paint: [[row label, code, grams]], charges: [[label, amount, shop, billNo]],
// labour: [[section, work, amount, person?, bill index?]]: the accountant types the workshop manager's labour, on the claim's bill unless told.
async function costSheet(jobId, { use = [], paint = [], charges = [], labour = [], extra = 0 } = {}) {
  await as("accounts", async () => {
    const c = await get(`/api/jobs/${jobId}/costing`);
    const entries = [];
    const written = new Set(use.map(([label, detail]) => ROW(label, detail).id));
    // Whatever stores already issued to the job is on the paper too, at least that much.
    for (const l of [...c.paint, ...c.denting, ...c.insurance]) {
      if (!l.issued || l.kind !== "Stock" || (l.rowId != null && written.has(l.rowId))) continue;
      entries.push({ rowId: l.rowId, part: l.part, stockItemId: l.rowId == null ? l.stockItemId : null, quantity: l.issued + extra, colourCode: "", amount: null, supplierId: null, billNo: "", terms: null, note: "" });
    }
    for (const [label, detail, qty] of use) {
      const r = ROW(label, detail);
      const issued = [...c.paint, ...c.denting, ...c.insurance].find((l) => l.rowId === r.id)?.issued ?? 0;
      entries.push({ rowId: r.id, part: r.part, stockItemId: null, quantity: Math.max(qty, issued), colourCode: "", amount: null, supplierId: null, billNo: "", terms: null, note: "" });
    }
    for (const [label, code, grams] of paint) entries.push({ rowId: ROW(label).id, part: "Paint", stockItemId: null, quantity: grams, colourCode: code, amount: null, supplierId: null, billNo: "", terms: null, note: "" });
    for (const [label, amount, shop, billNo] of charges) entries.push({ rowId: ROW(label).id, part: "InsuranceConsumables", stockItemId: null, quantity: 0, colourCode: "", amount, supplierId: SHOP(shop), billNo, terms: "Cash", note: "" });
    await put(`/api/jobs/${jobId}/costing`, { version: c.version, entries, labour: labour.map(([section, description, amount, person, bill]) =>
      ({ section, description, amount, bill: c.bills[bill ?? 0].id, employeeId: person ? EMP(person) : null })),
      signedByStoreKeeper: true, signedByWorkshopManager: true, note: "" });
  });
  await as("manager", async () => {
    const c = await get(`/api/jobs/${jobId}/costing`);
    if (!c.canLock) throw new Error(`Costing sheet of job ${jobId} can't be locked: ${c.blocking.join(" ")}`);
    await post(`/api/jobs/${jobId}/costing/lock`, { version: c.version });
  });
}
// The service advisor uploads the finish photos before the first invoice of a job.
const photographed = new Set();
async function invoice(jobId, kind) {
  if (!photographed.has(jobId)) { await attach(jobId, 7, "finished-vehicle.pdf"); photographed.add(jobId); }
  return (await post(`/api/jobs/${jobId}/invoices`, { kind, overrideReason: "" })).id;
}
async function receive(invoiceId, r) {
  const v = await get(`/api/invoices/${invoiceId}`);
  return post(`/api/invoices/${invoiceId}/receipts`, { version: v.version, amount: r.amount ?? v.balance, date: r.date ?? today, method: r.method, reference: r.reference ?? "",
    chequeNo: r.chequeNo ?? "", chequeBank: r.chequeBank ?? "", chequeDate: r.chequeDate ?? null, deduction: r.deduction ?? null, deductionReason: r.deductionReason ?? "" });
}

// ---------------------------------------------------------------- job 1: insurance, finished, invoiced, insurer paid by cheque
let j = await newJob({ type: "Insurance", insurer: "Sri Lanka", claim: "A210A-0097412", policy: "VM-1102-55871", customer: "S. Gunasekara", phone: "0712233441", town: "Homagama",
  plate: "CBK-4418", make: "Suzuki", model: "Wagon R", body: "Kei", daysIn: 12, mileage: 68400, assessor: "Mr. S. Bandara", promised: -2 });
let est = await addLines(j.estimates[0].id, [
  ["Parts", "F/Bumper", 38000, "RC"], ["Parts", "Head lamp LH", 52000, "RC"], ["Parts", "Fog lamp cowl LH", 6000, "RC"], ["Parts", "Lower grill", 14000, "RC"],
  ["Misc", "Bumper clips", 1000], ["Misc", "Double tape", 1000],
  ["RemoveRefit", "Remove and refit front bumper and lamps", 9400],
  ["Repair", "Bonnet", 7500], ["Repair", "Rain post member bar", 4800], ["Repair", "Fender mounting", 6500], ["Repair", "Head lamp mount panel", 6500],
  ["Paint", "Front bumper", 14000], ["Paint", "Bonnet", 16000], ["Paint", "Fender LH", 12000], ["Paint", "Head lamp mount panel", 9000], ["Paint", "Wheel arch liner", 4000],
]);
await assess(est.id, "Mr. S. Bandara", 11, {
  "Repair:Bonnet": 6500, "Repair:Fender mounting": ["G", "G1"], "Repair:Head lamp mount panel": ["G", "G1"],
  "Paint:Front bumper": ["G", "G2"], "Paint:Bonnet": ["G", "G2"], "Paint:Fender LH": ["G", "G2"], "Paint:Wheel arch liner": ["G", "G2"], "Paint:Head lamp mount panel": ["G", "G2"],
  "Lower grill": ["OA", 14000, 50],
}, [["G1", 12000], ["G2", 51000]]);
await panels(j.id, "Kei", [["fbumper", "ReplacePaint"], ["bonnet", "DentPaint"], ["fender_l", "Paint"], ["headlamp_l", "Replace"]]);
await sections(j.id, ["Denting", "Painting", "SpareParts"]);
await buyParts(j.id, [
  ["F/Bumper", "Maradana Motor Parts", "Panchikawatta Auto Spares", "PAS-2291", "Credit", 29500],
  ["Head lamp LH", "Nippon Parts Center", "Panchikawatta Auto Spares", "PAS-2291", "Credit", 41000],
  ["Fog lamp cowl LH", "Maradana Motor Parts", "Maradana Motor Parts", "MMP-7781", "Cash", 4200],
  ["Lower grill", "Toyota agent", "Nippon Parts Center", "NPC-1180", "Credit", 11500],
], 10);
await receiveParts(j.id, true);
await work(j.id, "Denting", [["Ruwan Silva", 60], ["Chamara Bandara", 40]], "Done", 12000);
await work(j.id, "SpareParts", [["Kasun Jayasuriya", 100]], "Done", 3000);
await post("/api/paint/mixes", { jobId: j.id, formulaId: (await formula("Z7T")).id, grams: 600, atHandover: false });
await post("/api/stores/issue", { jobId: j.id, section: "Painting", itemId: ITEM("Lacquer (Nippon)"), quantity: 0.75, note: "", atHandover: false });
await post("/api/stores/issue", { jobId: j.id, section: "Painting", itemId: ITEM("Hardener"), quantity: 0.25, note: "", atHandover: false });
await post("/api/stores/issue", { jobId: j.id, section: "Denting", itemId: ITEM("2K filler"), quantity: 0.5, note: "", atHandover: false });
await work(j.id, "Painting", [["Sahan Fernando", 100]], "Done");
await costSheet(j.id, {
  use: [["Sanding papers", "320", 6], ["Sanding papers", "800", 4], ["Sanding papers", "1500", 3], ["Masking tape", "", 2], ["Papers", "", 10], ["Tack cloth", "", 1],
    ["2K thinner", "", 1], ["Lacquer (Nippon)", "", 0.75], ["Cotton waste", "", 0.5], ["Flap disc", "", 1], ["Cutting disc", "", 1], ["Clips", "", 8], ["Double tape", "", 1]],
  paint: [["Paint, main", "Z7T", 650]],
  charges: [["Wheel alignment", 3500, "Super Tyre Centre", "STC-4471"]],
  labour: [["Denting", "Bonnet, fender mounting and lamp panel", 12000], ["SpareParts", "Fitting lamps and grille", 3000]],
});
let inv = await invoice(j.id, "Insurer");
await receive(inv, { method: "Cheque", amount: 100000, chequeNo: "004418", chequeBank: "Bank of Ceylon", chequeDate: ahead(2) });
const cb1 = await invoice(j.id, "Customer");
await receive(cb1, { method: "Cash" });
say(`${j.jobNo}: finished, invoiced, part paid by a cheque still to deposit`);

// ---------------------------------------------------------------- job 2: insurance, finished earlier, paid with a deduction, customer still owes
j = await newJob({ type: "Insurance", insurer: "Ceylinco", claim: "CEY-55821", policy: "PV-77812", customer: "K. Gunawardena", phone: "0701122334", town: "Maharagama",
  plate: "CAH-1180", make: "Honda", model: "Grace", body: "Sedan", daysIn: 13, mileage: 91200, assessor: "Mr. R. Jayawardena", promised: -4 });
est = await addLines(j.estimates[0].id, [
  ["Parts", "Rear bumper", 46000, "RC"], ["Parts", "Tail lamp RH", 28000, "RC"],
  ["Repair", "Boot lid", 9500], ["Repair", "Rear panel", 8000], ["Paint", "Rear bumper", 15000], ["Paint", "Boot lid", 16000], ["Paint", "Quarter panel RH", 12000],
  ["RemoveRefit", "Remove and refit rear bumper", 4500],
]);
await assess(est.id, "Mr. R. Jayawardena", 12, { "Rear panel": 6500, "Quarter panel RH": ["OA", 12000, 50] });
await panels(j.id, "Sedan", [["rbumper", "ReplacePaint"], ["boot", "DentPaint"], ["quarter_r", "Paint"], ["taillamp_r", "Replace"]]);
await sections(j.id, ["Denting", "Painting", "SpareParts"]);
await buyParts(j.id, [["Rear bumper", "Panchikawatta Auto Spares", "Nippon Parts Center", "NPC-1102", "Credit", 36500], ["Tail lamp RH", "Nippon Parts Center", "Nippon Parts Center", "NPC-1102", "Credit", 21800]], 12);
await receiveParts(j.id, true);
await work(j.id, "Denting", [["Kasun Jayasuriya", 100]], "Done", 9000);
await work(j.id, "SpareParts", [["Kasun Jayasuriya", 100]], "Done", 2500);
await post("/api/paint/mixes", { jobId: j.id, formulaId: (await formula("NH788P")).id, grams: 700, atHandover: false });
await post("/api/stores/issue", { jobId: j.id, section: "Painting", itemId: ITEM("Lacquer (Nippon)"), quantity: 1, note: "", atHandover: false });
await work(j.id, "Painting", [["Nimal Perera", 100]], "Done");
await costSheet(j.id, {
  use: [["Sanding papers", "320", 5], ["Sanding papers", "1200", 3], ["Masking tape", "", 2], ["2K filler", "", 0.25], ["Tack cloth", "", 1], ["2K thinner", "", 1], ["Grinding disc", "", 1]],
  paint: [["Paint, main", "NH788P", 700]],
  labour: [["Denting", "Boot lid and rear panel", 9000], ["SpareParts", "Fitting tail lamp and boot parts", 2500]],
});
const job2 = j.id;
inv = await invoice(j.id, "Insurer");
const rcp = await receive(inv, { method: "Cheque", chequeNo: "118204", chequeBank: "Commercial Bank", chequeDate: ago(2), deduction: 3500, deductionReason: "Paint allowed lower",
  amount: (await get(`/api/invoices/${inv}`)).balance - 3500 });
const rcpts = (await get(`/api/invoices/${inv}`)).receipts;
await post(`/api/receipts/${rcpts[0].id}/deposit`, { version: rcpts[0].version });
await invoice(j.id, "Customer");
say(`${j.jobNo}: insurer paid less a deduction, cheque deposited, customer bill still open`);

// ---------------------------------------------------------------- job 3: insurance, approved, in the workshop
j = await newJob({ type: "Insurance", insurer: "HNB", claim: "HNB-77120", policy: "MV-2290114", customer: "R. Wijesinghe", phone: "0712233445", town: "Kottawa",
  plate: "CAB-7735", make: "Toyota", model: "Raize", body: "Suv", daysIn: 6, mileage: 22100, assessor: "Mr. P. Dias", promised: 3 });
est = await addLines(j.estimates[0].id, [
  ["Parts", "Front bumper", 58000, "RC"], ["Parts", "Head lamp RH", 96000, "RC"], ["Parts", "Radiator support", 22000, "RC"],
  ["Repair", "Bonnet", 9000], ["Repair", "Fender RH", 7500], ["Repair", "Apron RH", 12000],
  ["Paint", "Front bumper", 16000], ["Paint", "Bonnet", 18000], ["Paint", "Fender RH", 13000],
  ["RemoveRefit", "Remove and refit front assembly", 11000], ["Misc", "Clips and screws", 2500],
]);
await assess(est.id, "Mr. P. Dias", 5, { "Parts:Front bumper": ["Q"], "Parts:Head lamp RH": ["Q"], "Apron RH": 10000, "Clips and screws": ["NN"], "Radiator support": ["DR"] });
await quote(j.id, 5, [["Front bumper", 58000, "Maradana Motor Parts"], ["Head lamp RH", 96000, "Nippon Parts Center"]]);
await assessorPrices(j.id, 4, [["Front bumper", 52000, "Panchikawatta Auto Spares"], ["Head lamp RH", 88000, "Nippon Parts Center"]]);
// The radiator support moved to the DR supplementary. It was taken off and shown to the assessor, and he allowed it there.
const drEst = (await get(`/api/jobs/${j.id}`)).estimates.find((e) => e.isDr);
await assess(drEst.id, "Mr. P. Dias", 3, { "Radiator support": 18000 });
// The customer also wants the rear buffer done, paid by himself, outside the claim.
const own = await post(`/api/jobs/${j.id}/supplementaries?paidByCustomer=true`);
await addLines(own.id, [["Repair", "Rear buffer dent", 6000], ["Paint", "Rear buffer", 12500]]);
await panels(j.id, "Suv", [["fbumper", "ReplacePaint"], ["bonnet", "DentPaint"], ["fender_r", "DentPaint"], ["headlamp_r", "Replace"], ["fdoor_r", "TouchUp"], ["rbumper", "DentPaint"]]);
await sections(j.id, ["Denting", "Painting", "SpareParts"]);
await buyParts(j.id, [["Front bumper", "Maradana Motor Parts", "Panchikawatta Auto Spares", "PAS-2340", "Credit", 47000], ["Head lamp RH", "Nippon Parts Center", "Nippon Parts Center", "NPC-1210", "Credit", 72500]], 4);
await receiveParts(j.id, false);
await work(j.id, "Denting", [["Ruwan Silva", 100]], "Done", 14000, 0, { jigMounting: true });
await post("/api/paint/mixes", { jobId: j.id, formulaId: (await formula("218")).id, grams: 450, atHandover: false });
await work(j.id, "Painting", [["Sahan Fernando", 100]], "InProgress", null, 2);
await post("/api/material-requests", { jobId: j.id, section: "Painting", itemId: ITEM("Lacquer (Nippon)"), quantity: 0.5, extra: false, reason: "", employeeId: EMP("Sahan Fernando") });
say(`${j.jobNo}: parts priced by the assessor after the garage's quotation, radiator support allowed after a dismantle report, denting done, painting under way, rear buffer paid by the customer`);

// ---------------------------------------------------------------- job 4: insurance, waiting for the assessor
// Opened with a claim and a mechanical repair together; the signed inventory sheet is not back yet, so check-in shows incomplete.
j = await newJob({ type: "Insurance", categories: ["Insurance", "Mechanical"], insurer: "Fairfirst", claim: "FF-30021", policy: "FFM-551203", customer: "T. Rajapaksha", phone: "0754433221", town: "Pannipitiya",
  plate: "CBF-9035", make: "Toyota", model: "Premio", body: "Sedan", daysIn: 2, mileage: 54300, assessor: "Mr. N. Kumara", noSheet: true });
await addLines(j.estimates.find((e) => e.paidByCustomer).id, [["Mechanical", "Replace front brake pads", 9500], ["Mechanical", "Brake fluid flush", 3500]]);
await addLines(j.estimates[0].id, [
  ["Parts", "Rear door LH", 72000, "RC"], ["Repair", "Quarter panel LH", 14000], ["Repair", "C post LH", 6500],
  ["Paint", "Rear door LH", 14000], ["Paint", "Quarter panel LH", 13000], ["RemoveRefit", "Remove and refit door trims", 3500],
]);
await panels(j.id, "Sedan", [["rdoor_l", "ReplacePaint"], ["quarter_l", "DentPaint"], ["cpillar_l", "DentPaint"]]);
say(`${j.jobNo}: claim estimate with the assessor, mechanical work for the customer on the work order, check-in sheet not attached yet`);

// ---------------------------------------------------------------- job 5: insurance, work allowed before approval
j = await newJob({ type: "Insurance", insurer: "Sri Lanka", claim: "A210A-0101552", policy: "VM-1102-60911", customer: "P. Ranasinghe", phone: "0754433229", town: "Godagama",
  plate: "PI-5521", make: "Suzuki", model: "Every", body: "Van", daysIn: 3, mileage: 120500, assessor: "Mr. S. Bandara", promised: 4 });
await addLines(j.estimates[0].id, [
  ["Repair", "Front panel", 9000], ["Repair", "Apron LH", 12000], ["Repair", "Fender inner cover LH", 4000], ["Parts", "Front fender LH", 18000, "RC"],
  ["RemoveRefit", "Remove and refit front bumper", 1000], ["RemoveRefit", "Remove and refit head lamp", 800], ["Paint", "Front panel", 11000], ["Paint", "Fender LH", 10000],
]);
j = await get(`/api/jobs/${j.id}`);
await post(`/api/jobs/${j.id}/work-before-approval`, { version: j.version, allowed: true, allowedBy: "Mr. S. Bandara", how: "By phone" });
await sections(j.id, ["Denting"]);
await work(j.id, "Denting", [["Ruwan Silva", 50], ["Kasun Jayasuriya", 50]], "InProgress", 10000, 3);
say(`${j.jobNo}: assessor allowed work by phone, denting started`);

// ---------------------------------------------------------------- job 6: insurance with a supplementary
j = await newJob({ type: "Insurance", insurer: "Allianz", claim: "ALZ-88710", policy: "ALZ-M-77102", customer: "N. Senarath", phone: "0763344551", town: "Athurugiriya",
  plate: "KX-3390", make: "Nissan", model: "Leaf", body: "Hatchback", daysIn: 5, mileage: 48800, assessor: "Mr. A. Peiris", promised: 5 });
est = await addLines(j.estimates[0].id, [["Repair", "Front door RH", 9000], ["Paint", "Front door RH", 13000], ["Paint", "Rear door RH", 12000], ["Parts", "Door mirror RH", 34000, "RC"], ["Parts", "Door hinge RH", 9500, "RC"]]);
// The hinge is marked DR: it waits out of purchasing until the assessor sees it after dismantling.
await assess(est.id, "Mr. A. Peiris", 4, { "Rear door RH": ["US"], "Door mirror RH": ["Q"], "Door hinge RH": ["DR"] });
await quote(j.id, 3, [["Door mirror RH", 34000, "Nippon Parts Center"]]);
await sections(j.id, ["Denting", "Painting"]);
await work(j.id, "Denting", [["Kasun Jayasuriya", 100]], "InProgress", 6000, 1);
const sup = await post(`/api/jobs/${j.id}/supplementaries`);
await addLines(sup.id, [["Repair", "B post RH", 7000], ["Parts", "Door moulding RH", 6500, "RC"], ["Paint", "B post RH", 6000]]);
// The customer also brings a second claim form, with another insurer, for older damage on the other side.
const claim2 = await post(`/api/jobs/${j.id}/claims`, { insurerId: INS("Ceylinco"), claimNo: "CGI-552019", policyNo: "CG-M-11820", accidentDate: ago(40) });
const c2 = await addLines(claim2.id, [["Repair", "Rear bumper LH corner", 6500], ["Paint", "Rear bumper", 11000]]);
await assess(c2.id, "Mr. R. Gunawardena", 2);
say(`${j.jobNo}: approved, door mirror quotation with the assessor, supplementary S1 found during work, and a second claim with Ceylinco approved`);

// ---------------------------------------------------------------- job 7: personal job with an advance
j = await newJob({ type: "Personal", customer: "M. Silva", phone: "0779988776", town: "Homagama", plate: "CAX-2067", make: "Toyota", model: "Vitz", body: "Hatchback", daysIn: 4, mileage: 61000, promised: 2 });
await addLines(j.estimates[0].id, [["Repair", "Rear bumper", 8000], ["Repair", "Boot lid", 6000], ["Paint", "Rear bumper", 9000], ["Paint", "Boot lid", 11000]]);
await post(`/api/jobs/${j.id}/advances`, { amount: 15000, date: ago(4), method: "Cash", reference: "", chequeNo: "", chequeBank: "", chequeDate: null });
await sections(j.id, ["Denting", "Painting"]);
await work(j.id, "Denting", [["Ruwan Silva", 100]], "InProgress", 5000, 2);
say(`${j.jobNo}: personal job, advance of 15,000 taken`);

// ---------------------------------------------------------------- job 8: personal job, finished, customer paying by cheque
j = await newJob({ type: "Personal", customer: "H. Abeysekara", phone: "0712299887", town: "Meegoda", plate: "CAT-5512", make: "Honda", model: "Vezel", body: "Suv", daysIn: 8, mileage: 39900, promised: -1 });
await addLines(j.estimates[0].id, [["Repair", "Front door LH", 9500], ["Paint", "Front door LH", 14000], ["Paint", "Fender LH", 13000], ["Misc", "Polish", 4500]]);
await sections(j.id, ["Denting", "Painting"]);
await work(j.id, "Denting", [["Kasun Jayasuriya", 100]], "Done", 6000);
await post("/api/paint/mixes", { jobId: j.id, formulaId: (await formula("1F7")).id, grams: 380, atHandover: false });
await panels(j.id, "Suv", [["fdoor_l", "DentPaint"], ["fender_l", "Paint"], ["rdoor_l", "TouchUp"]]);
await work(j.id, "Painting", [["Nimal Perera", 100]], "Done");
await costSheet(j.id, {
  use: [["Sanding papers", "400", 4], ["Sanding papers", "800", 4], ["Masking tape", "", 1], ["2K filler", "", 0.2], ["Lacquer (Rapid)", "", 0.5], ["Cotton waste", "", 0.25]],
  paint: [["Paint, main", "1F7", 420]],
  labour: [["Denting", "Front door LH", 6000]],
});
// Outside work for this job: a wheel alignment given free, and a body wash charged to the customer.
await post("/api/expenses", { kind: "Expense", date: ago(1), category: "Repair and maintenance", description: "Wheel alignment, Lanka Tyre Centre", employeeId: null, amount: 2500, paidFrom: 1000,
  jobId: j.id, charge: "FreeService", billPrice: 3000 });
await post("/api/expenses", { kind: "Expense", date: ago(1), category: "Repair and maintenance", description: "Body wash", employeeId: null, amount: 800, paidFrom: 1000,
  jobId: j.id, charge: "ChargeCustomer", billPrice: 1200 });
inv = await invoice(j.id, "Customer");
// The person who sent this customer gets a commission: the garage's own cost, never on the bill.
await post("/api/expenses", { kind: "Expense", date: ago(0), category: "Commission", description: "Referral of H. Abeysekara", employeeId: null, amount: 2000, paidFrom: 1000,
  jobId: j.id, charge: "CostOnly", billPrice: null, paidTo: "Sunil (Meegoda three wheel park)" });
await receive(inv, { method: "Cheque", amount: 25000, chequeNo: "882131", chequeBank: "Sampath Bank", chequeDate: ahead(5) });
say(`${j.jobNo}: finished, customer gave a post dated cheque for part of the bill`);

// ---------------------------------------------------------------- job 9: mechanical job, finished and paid
j = await newJob({ type: "Mechanical", customer: "M. Silva", phone: "077 998 8776", town: "Homagama", plate: "KQ-7712", make: "Toyota", model: "Aqua", body: "Hatchback", daysIn: 1, mileage: 132400, promised: 0 });
await addLines(j.estimates[0].id, [["Mechanical", "Hybrid service", 12500], ["Mechanical", "Brake pads front", 7250], ["Parts", "Engine oil and filter", 14200]]);
await sections(j.id, ["Mechanical"]);
await post("/api/stores/issue", { jobId: j.id, section: "Mechanical", itemId: ITEM("Engine oil 0W-20"), quantity: 4, note: "", atHandover: false });
await post("/api/stores/issue", { jobId: j.id, section: "Mechanical", itemId: ITEM("Oil filter, Toyota"), quantity: 1, note: "", atHandover: false });
await post("/api/stores/issue", { jobId: j.id, section: "Mechanical", itemId: ITEM("Brake pads, front, Aqua"), quantity: 1, note: "", atHandover: false });
await work(j.id, "Mechanical", [["Dinesh Kumara", 100]], "Done", 3000);
await costSheet(j.id, { use: [["Brake oil", "", 0.25]], labour: [["Mechanical", "Hybrid service and front brake pads", 3000]] });
inv = await invoice(j.id, "Customer");
await receive(inv, { method: "Card", reference: "POS 552190" });
say(`${j.jobNo}: service done, paid by card. M. Silva's second vehicle, so one customer record`);

// ---------------------------------------------------------------- job 10: just came in
j = await newJob({ type: "Insurance", insurer: "LOLC", claim: "LOLC-22018", policy: "LG-90021", customer: "Wijaya Constructions", phone: "0112400500", town: "Padukka",
  plate: "PH-2231", make: "Toyota", model: "Hilux", body: "DoubleCab", daysIn: 0, mileage: 84500, assessor: "" });
await addLines(j.estimates[0].id, [["Repair", "Tailgate", 8500], ["Paint", "Tailgate", 15000], ["Parts", "Rear bumper step", 42000, "RC"]]);
say(`${j.jobNo}: came in today, estimate being written`);

// ---------------------------------------------------------------- repaint of job 2: the garage's own cost
const rp = await post(`/api/jobs/${job2}/repaint`, { note: "Boot lid, small colour difference seen at delivery" });
await panels(rp.id, "Sedan", [["boot", "TouchUp"]]);
await sections(rp.id, ["Painting"]);
await post("/api/paint/mixes", { jobId: rp.id, formulaId: (await formula("NH788P")).id, grams: 150, atHandover: false });
await work(rp.id, "Painting", [["Nimal Perera", 100]], "Done");
// The accountant enters the repaint costing sheet; saving takes the items out of stores. The workshop manager decides later
// how much of the cost the painters of the first job bear.
await as("accounts", async () => {
  const items = await get("/api/stock-items");
  const id = (name) => items.find((i) => i.name === name).id;
  await put(`/api/jobs/${rp.id}/repaint-sheet`, { version: null, note: "Boot lid flatted and lacquered again",
    items: [{ itemId: id("Sanding paper 1500"), quantity: 2 }, { itemId: id("Masking tape"), quantity: 1 }, { itemId: id("Lacquer (Nippon)"), quantity: 0.25 }] });
});
say(`${(await get(`/api/jobs/${rp.id}`)).jobNo}: repaint of a finished job, counted as a loss`);

// ---------------------------------------------------------------- money out during the week
const expenses = [
  [6, "Food and beverage", "Staff lunch", 4800], [6, "Transport", "Three wheeler to Panchikawatta for parts", 1500], [5, "Rent and utilities", "CEB bill, this month", 18600],
  [4, "Food and beverage", "Tea and sugar", 950], [3, "Tools and equipment", "Rivet gun", 6200], [2, "Transport", "Fuel for the parts run", 3000],
  [1, "Repair and maintenance", "Compressor service", 7500], [0, "Food and beverage", "Staff lunch", 5200],
];
const cats = (await get("/api/expenses?range=week")).categories;
for (const [d, cat, what, amount] of expenses) {
  // Small everyday spending comes out of petty cash, which is topped up from cash in hand back to the float.
  const petty = amount <= 5200 && ["Food and beverage", "Transport"].includes(cat);
  await post("/api/expenses", { kind: "Expense", date: ago(d), category: cats.includes(cat) ? cat : (() => { throw new Error(`Unknown expense category ${cat}`); })(), description: what, employeeId: null, amount, paidFrom: petty ? 1005 : 1000 });
  if (petty && d > 0) {
    const pc = await get(`/api/petty-cash?date=${ago(d)}`);
    if (pc.topUpNeeded > 0) await post("/api/cash-moves", { kind: "CashToPetty", date: ago(d), amount: pc.topUpNeeded, note: "" });
  }
}
await post("/api/expenses", { kind: "Salary", date: ago(2), category: "", description: "", employeeId: EMP("Nadeesha Wickramasinghe"), amount: 45000, paidFrom: 1010 });
const owed = (await get("/api/expenses?range=month")).workers;
for (const w of owed.slice(0, 3)) {
  await post("/api/expenses", { kind: "Worker", date: ago(1), category: "", description: "", employeeId: w.employeeId, amount: Math.round(w.balance / 2), paidFrom: 1000 });
}
const bills = (await get("/api/purchasing")).creditBills.filter((b) => b.balance > 0 && !b.cancelled);
const paintBill = bills.find((b) => b.billNo === "LAP-5521");
if (paintBill) await post(`/api/bills/${paintBill.id}/pay`, { version: paintBill.version, amount: paintBill.balance, paidOn: ago(1), method: "Bank", reference: "Online transfer" });
say("Expenses, a salary, worker payments and one shop bill paid");

// ---------------------------------------------------------------- done
console.log("\nDemo data loaded. Everything here is made up.");
console.log(`Open http://${HOST}:${PORT} and sign in as ${USER}.`);
if (madeLogins.length) {
  console.log(`Staff logins, all with the password ${STAFF_PASSWORD}:`);
  for (const [u, r] of madeLogins) console.log(`  ${u.padEnd(11)} ${r}`);
}
