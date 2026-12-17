// Clicks through the main flow in a real browser and saves screenshots. Fails loudly on any page error.
import puppeteer from "puppeteer-core";

const BASE = process.env.BASE ?? "http://greenauto.localhost:5080";
const shots = process.env.SHOTS ?? "./shots";
import { mkdirSync } from "node:fs"; mkdirSync(shots, { recursive: true });
const browser = await puppeteer.launch({
  executablePath: process.env.CHROME ?? "/usr/bin/google-chrome", headless: true,
  args: ["--no-sandbox", "--disable-gpu", "--host-resolver-rules=MAP *.localhost 127.0.0.1"],
});
const page = await browser.newPage();
await page.setViewport({ width: 1440, height: 900, deviceScaleFactor: 1 });
const errors = [];
page.on("pageerror", (e) => errors.push("pageerror: " + e.message));
page.on("console", (m) => { if (m.type() === "error") errors.push("console: " + m.text()); });
page.on("dialog", (d) => d.accept());
const d = new Date(Date.now() - 4 * 86400000 + 5.5 * 3600000).toISOString().slice(0, 10);
const today = new Date(Date.now() + 5.5 * 3600000).toISOString().slice(0, 10);
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const shot = async (n) => { await wait(400); await page.screenshot({ path: `${shots}/${n}.png` }); };
const clickText = async (sel, text) => {
  const els = await page.$$(sel);
  for (const el of els) { const t = await el.evaluate((e) => e.textContent?.trim() ?? ""); if (t.includes(text)) { await el.click(); return; } }
  throw new Error(`No ${sel} with text ${text}`);
};
const call = (method, url, body) => page.evaluate(async (m, u, b) => {
  const r = await fetch(u, { method: m, headers: { "Content-Type": "application/json", "X-Velkora-Request": "1" }, body: b ? JSON.stringify(b) : undefined });
  const t = await r.text(); if (!r.ok) throw new Error(u + " " + r.status + " " + t); return t ? JSON.parse(t) : null;
}, method, url, body);

await page.goto(BASE, { waitUntil: "networkidle0" });
await shot("01-signin");
await page.type("#u", "owner");
await page.type("#p", "GreenAuto#2026");
await clickText("button", "Sign in");
await page.waitForSelector(".rail");
await shot("02-home-empty");

// An insurer is needed for insurance jobs.
if ((await call("GET", "/api/insurers")).length === 0) await call("POST", "/api/insurers", { name: "Sri Lanka Insurance" });

// New job through the form.
await clickText("button", "New job");
await page.waitForSelector("input[placeholder='CAB-7735']");
await page.type("input[placeholder='CAB-7735']", "CBK-4418");
await wait(900);
await page.type("input[placeholder='Toyota']", "Suzuki");
await page.type("input[placeholder='Raize']", "Wagon R");
const selects = await page.$$("select.inp");
await selects[0].select("Hatchback");
const inputs = await page.$$("input.inp");
await inputs[4].type("Nimal Jayasinghe");
await inputs[5].type("0712345678");
const insurerOpt = await page.$$eval("select.inp", (s) => s[1].options[1]?.value);
await selects[1].select(insurerOpt);
await page.$eval("input[type=date]", (el, v) => {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set;
  setter.call(el, v); el.dispatchEvent(new Event("input", { bubbles: true }));
}, d);
await shot("03-new-job");
await clickText("button", "Open job");
await page.waitForFunction(() => location.pathname.match(/^\/jobs\/\d+$/));
const jobId = Number(page.url().split("/").pop());
await shot("04-job-card-new");

// The Raize job opened earlier by the API test, used for the full assessor flow.
let jobs = await call("GET", "/api/jobs?q=CAB7735");
if (jobs.items.length === 0) {
  const insurer = (await call("GET", "/api/insurers"))[0];
  await call("POST", "/api/jobs", { jobType: "Insurance", customerName: "S. Gunasekara", customerPhone: "0771234567", province: "WP", plateNo: "CAB-7735",
    make: "Toyota", model: "Raize", bodyType: "Suv", insurerId: insurer.id, claimNo: "A210A-0097412", accidentDate: d });
  jobs = await call("GET", "/api/jobs?q=CAB7735");
}
const raize = jobs.items[0];
const job = await call("GET", `/api/jobs/${raize.id}`);
const estId = job.estimates[0].id;
const lines = [
  [1, "Parts", "F/Bumper", "RC", 45000], [4, "Parts", "Fog lamp LH", "RC", 9000], [6, "Parts", "Head lamp LH", "RC", 60000],
  [8, "Parts", "Bonnet", "RC", 38000], [10, "Parts", "Radiator", "RC", 30000], [11, "Parts", "Fog lamp cowl LH", "RC", 7000],
  [12, "Parts", "Lower grill", "AP", 16000], [14, "Parts", "Rain post member bar", "RC", 12000],
  [22, "Misc", "Bumper clips", "None", 2000], [23, "Misc", "Double tape", "None", 2000],
  [31, "RemoveRefit", "Remove and refit, lines 31 to 38", "None", 12800], [46, "RemoveRefit", "Remove and refit, lines 46 to 52", "None", 6200],
  [53, "Repair", "A post LH", "None", 18000], [54, "Repair", "Fender mounting", "None", 15000], [55, "Repair", "Head lamp mount panel", "None", 15000],
  [56, "Repair", "Mount with car-o-liner bench", "None", 18000],
  [58, "Paint", "F/Bumper, bonnet, bonnet hinge, fender LH", "None", 54000], [62, "Paint", "A post LH", "None", 12500],
];
const existing = await call("GET", `/api/estimates/${estId}`);
if (existing.lines.length === 0) {
  for (const [no, section, description, basis, amount] of lines.slice(1))
    await call("POST", `/api/estimates/${estId}/lines`, { lineNo: no, section, description, basis, quantity: 1, amount });
}

// Add line 1 through the form.
await page.goto(`${BASE}/estimates/${estId}`, { waitUntil: "networkidle0" });
if (existing.lines.length === 0) {
  await page.type("input[placeholder='auto']", "1");
  const descr = await page.$$("form input.cell-in");
  await descr[1].type("F/Bumper");
  await descr[2].type("45000");
  await clickText("button", "Add line");
  await wait(700);
}
await shot("05-estimate-lines");

// Revision 1 in the browser: start, allow all, set a few codes, save and lock.
let est = await call("GET", `/api/estimates/${estId}`);
if (est.revisions.length === 0) {
  await page.$eval("input[placeholder='Mr. K. Fernando']", (el) => {
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set;
    setter.call(el, "Mr. K. Fernando"); el.dispatchEvent(new Event("input", { bubbles: true }));
  });
  await clickText("button", "New revision");
  await page.waitForSelector("th.openh");
  await clickText("button", "Allow the");
  const byNo = async (no, value) => page.select(`select[aria-label='Decision for line ${no}']`, value);
  await byNo(4, "DismantleReport"); await byNo(10, "DismantleReport"); await byNo(14, "DismantleReport"); await byNo(56, "DismantleReport");
  await byNo(22, "OwnersAccount"); await byNo(23, "OwnersAccount");
  await shot("06-revision-1-draft");
  await clickText("button", "Save revision");
  await page.waitForFunction(() => !document.querySelector("th.openh"), { timeout: 10000 });
  await shot("07-revision-1-locked");
}

// Revision 2 (blue pen) with groups, ref, deletions and moves, entered through the API.
est = await call("GET", `/api/estimates/${estId}`);
if (est.revisions.length === 1) {
  est = await call("POST", `/api/estimates/${estId}/revisions`, { visitDate: today, assessorName: "Mr. K. Fernando", pen: "Blue", notes: "Buffer repair only" });
  const rev = est.revisions.find((r) => !r.isLocked);
  const id = (no) => est.lines.find((l) => l.lineNo === no).id;
  const D = (no, code, extra = {}) => ({ lineId: id(no), code, basis: est.lines.find((l) => l.lineNo === no).basis, allowedAmount: null, movedToSection: null, groupLabel: null, refLineNo: null, customerPercent: null, remark: "", ...extra });
  const decisions = [
    D(1, "Allowed", { allowedAmount: 38000 }), D(4, "UseSame"), D(6, "Allowed", { allowedAmount: 52000 }),
    D(8, "Allowed", { allowedAmount: 6500, movedToSection: "Repair" }), D(10, "UseSame"), D(11, "Allowed", { allowedAmount: 6000 }),
    D(12, "Allowed", { allowedAmount: 14000 }), D(14, "Allowed", { allowedAmount: 4800, movedToSection: "Repair" }),
    D(22, "OwnersAccount", { customerPercent: 50 }), D(23, "OwnersAccount", { customerPercent: 50 }),
    D(31, "Grouped", { groupLabel: "A" }), D(46, "Ref", { refLineNo: 31 }), D(53, "Deleted"),
    D(54, "Grouped", { groupLabel: "B" }), D(55, "Grouped", { groupLabel: "B" }), D(56, "Deleted"),
    D(58, "Grouped", { groupLabel: "C" }), D(62, "Deleted"),
  ];
  est = await call("PUT", `/api/revisions/${rev.id}`, { version: rev.version, header: { visitDate: today, assessorName: "Mr. K. Fernando", pen: "Blue", notes: "Buffer repair only" },
    decisions, groups: [{ label: "A", allowedAmount: 9400 }, { label: "B", allowedAmount: 12000 }, { label: "C", allowedAmount: 51000 }] });
  const r2 = est.revisions.find((r) => !r.isLocked);
  await page.goto(`${BASE}/estimates/${estId}`, { waitUntil: "networkidle0" });
  await shot("08-revision-2-draft");
  est = await call("POST", `/api/revisions/${r2.id}/lock`, { version: r2.version });
}
await page.goto(`${BASE}/estimates/${estId}`, { waitUntil: "networkidle0" });
await shot("09-revision-2-locked");
const summary = (await call("GET", `/api/estimates/${estId}`)).summary;
console.log("insurer", summary.insurerTotal, "customer", summary.customerTotal, "pending", summary.pendingLines, JSON.stringify(summary.insurerBySection));

// Work before approval and a supplementary.
let j = await call("GET", `/api/jobs/${raize.id}`);
if (!j.workAllowedBeforeApproval)
  await call("POST", `/api/jobs/${raize.id}/work-before-approval`, { version: j.version, allowed: true, allowedBy: "Mr. K. Fernando", how: "By phone" });
if (j.estimates.length === 1) {
  const s1 = await call("POST", `/api/jobs/${raize.id}/supplementaries`);
  await call("POST", `/api/estimates/${s1.id}/lines`, { lineNo: 1, section: "Repair", description: "Radiator support panel", basis: "None", quantity: 1, amount: 8000 });
  await call("POST", `/api/estimates/${s1.id}/lines`, { lineNo: 2, section: "Parts", description: "AC condenser", basis: "AP", quantity: 1, amount: 31000 });
}

// Panels through clicks.
await page.goto(`${BASE}/jobs/${raize.id}/panels`, { waitUntil: "networkidle0" });
await page.waitForSelector("path[data-panel='bonnet']");
await clickText("button", "Replace and paint"); await page.click("path[data-panel='fbumper']");
await clickText("button", "Denting and paint"); await page.click("path[data-panel='bonnet']"); await page.click("path[data-panel='fender_l']");
await clickText("button", "Paint"); await page.click("path[data-panel='apillar_l']");
const replaceBtns = await page.$$("button.btn.sm");
for (const b of replaceBtns) if ((await b.evaluate((e) => e.textContent.trim())) === "Replace") { await b.click(); break; }
await page.click("path[data-panel='headlamp_l']"); await page.click("path[data-panel='grille']");
await clickText("button", "Save panels");
await wait(800);
await shot("10-panels");

await page.goto(`${BASE}/jobs/${raize.id}`, { waitUntil: "networkidle0" });
await shot("11-job-card-raize");
await page.goto(`${BASE}/`, { waitUntil: "networkidle0" });
await shot("12-home");
await page.goto(`${BASE}/jobs`, { waitUntil: "networkidle0" });
await shot("13-jobs");
await page.goto(`${BASE}/settings`, { waitUntil: "networkidle0" });
await shot("14-settings");

console.log("new job id", jobId);
console.log(errors.length ? "ERRORS:\n" + errors.join("\n") : "no browser errors");
await browser.close();
