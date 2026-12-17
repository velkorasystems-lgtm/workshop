// Opens every screen changed in 1.7.0 in a real browser, as the owner of a test garage, and saves screenshots.
// Fails on any page error or console error. BASE, OWNER_PASS, SHOTS and CHROME can be set.
import puppeteer from "puppeteer-core";
import { mkdirSync } from "node:fs";

const BASE = process.env.BASE ?? "http://loadtest.localhost:5080";
const shots = process.env.SHOTS ?? "./shots-170";
mkdirSync(shots, { recursive: true });
const browser = await puppeteer.launch({ executablePath: process.env.CHROME ?? "/usr/bin/google-chrome", headless: true,
  args: ["--no-sandbox", "--disable-gpu", "--host-resolver-rules=MAP *.localhost 127.0.0.1"] });
const page = await browser.newPage();
await page.setViewport({ width: 1440, height: 900 });
const errors = [];
page.on("pageerror", (e) => errors.push("pageerror: " + e.message));
// A garage with no logo or letterhead uploaded answers 404 for those pictures; that is expected. Any other failed request is an error.
const pictures = /\/api\/(garage\/logo|garage\/images|settings\/images|letterhead|images)/;
page.on("response", (r) => { if (r.status() >= 400 && r.status() !== 403 && !pictures.test(r.url())) errors.push(`http ${r.status()}: ${r.url()}`); });
page.on("console", (m) => { if (m.type() === "error" && !m.text().startsWith("Failed to load resource")) errors.push("console: " + m.text()); });
page.on("dialog", (d) => d.accept());
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const shot = async (n) => { await wait(700); await page.screenshot({ path: `${shots}/${n}.png`, fullPage: true }); console.log("shot", n); };
const call = (method, url, body) => page.evaluate(async (m, u, b) => {
  const r = await fetch(u, { method: m, headers: { "Content-Type": "application/json", "X-Velkora-Request": "1" }, body: b ? JSON.stringify(b) : undefined });
  const t = await r.text(); if (!r.ok) throw new Error(u + " " + r.status + " " + t); return t ? JSON.parse(t) : null;
}, method, url, body);
const clickText = async (sel, text) => {
  for (const el of await page.$$(sel)) { const t = await el.evaluate((e) => e.textContent?.trim() ?? ""); if (t.includes(text)) { await el.click(); return; } }
  throw new Error(`No ${sel} with text ${text}`);
};
const go = async (path) => { await page.goto(BASE + path, { waitUntil: "networkidle0" }); };

await go("/");
await page.type("#u", "owner");
await page.type("#p", process.env.OWNER_PASS ?? "Load-test-owner-1");
await clickText("button", "Sign in");
await page.waitForSelector(".rail");

// Data to look at: a bank account, cards, a worker paid monthly, a stores item with a selling price, a mechanical job.
const today = new Date(Date.now() + 5.5 * 3600000).toISOString().slice(0, 10);
const banks = await call("GET", "/api/banks");
if (banks.accounts.length < 2) await call("POST", "/api/banks", { name: "Sampath current", bank: "Sampath Bank", branch: "Homagama", accountNo: "1029", isActive: true });
const banks2 = await call("GET", "/api/banks");
if (!banks2.cards.length) {
  await call("POST", "/api/cards", { kind: "Debit", last4: "4417", bank: "Sampath", bankAccountId: banks2.accounts[0].id, isActive: true });
  await call("POST", "/api/cards", { kind: "Credit", last4: "9021", bank: "HNB", bankAccountId: null, isActive: true });
}
await call("POST", "/api/cash-moves", { kind: "OwnerIn", date: today, amount: 200000, note: "UI test float" });
const emp = await call("POST", "/api/employees", { name: "UI monthly helper", trade: "Helper", phone: "", isActive: true, payBasis: "Monthly" });
await call("POST", "/api/expenses", { kind: "Advance", date: today, description: "", employeeId: emp.id, amount: 2500, paidFrom: 1000 });
const shops = await call("GET", "/api/purchasing");
const job = await call("POST", "/api/jobs", { jobType: "Mechanical", customerName: "UI Mech customer", customerPhone: "0771234567", customerAddress: "", province: "WP",
  plateNo: "UI-" + Date.now().toString().slice(-4), make: "Toyota", model: "Premio", bodyType: "Sedan", insurerId: null, claimNo: "", policyNo: "", accidentDate: null, vehicleInAt: null, mileageIn: null, notes: "" });
const jc = await call("GET", `/api/jobs/${job.id}`);
await call("POST", `/api/estimates/${jc.estimates[0].id}/lines`, { section: "Parts", description: "Water pump", basis: "None", quantity: 1, amount: 12000 });
await call("POST", `/api/estimates/${jc.estimates[0].id}/lines`, { section: "Mechanical", description: "Replace water pump", basis: "None", quantity: 1, amount: 6000 });

await go("/"); await shot("01-home");
await go(`/jobs?q=UI`); await shot("02-jobs-search");
await go(`/jobs/${job.id}?tab=estimate`); await shot("03-estimate-inline");
await go(`/jobs/${job.id}?tab=parts`); await shot("04-parts-customer-work");
await go(`/jobs/${job.id}?tab=details`); await shot("05-details-parties");
await clickText("button", "Change"); await shot("06-parties-edit");
await go(`/jobs/${job.id}?tab=costing`); await shot("07-costing-selling");
await go("/settings"); await shot("08-settings-banks-users");
const users = await call("GET", "/api/users");
const other = users.find((u) => u.role !== "Owner");
if (other) { await clickText("button", "Manage"); await shot("09-manage-login"); await page.keyboard.press("Escape"); }
await go("/accounts"); await shot("10-cash-flow");
await go("/expenses"); await shot("11-expenses");
await clickText("button", "Advance"); await shot("12-expense-advance");
await clickText("button", "Salary"); await page.select("select.inp", String(emp.id)).catch(() => {}); await shot("13-expense-salary");
await go("/outstanding"); await shot("14-outstanding-summary");
for (const [t, n] of [["To receive", "15"], ["Spare parts to pay", "16"], ["Materials to pay", "17"], ["Cheques and commission", "18"]]) { await clickText("button[role=tab]", t); await shot(`${n}-outstanding-${t.split(" ")[0].toLowerCase()}`); }
await go("/stores"); await shot("19-stores");
await go("/staff"); await shot("20-staff-pay");
await go("/repaints"); await shot("21-repaints-redirect");
console.log(errors.length ? "ERRORS:\n" + errors.join("\n") : "No page or console errors.");
await browser.close();
process.exit(errors.length ? 1 : 0);
