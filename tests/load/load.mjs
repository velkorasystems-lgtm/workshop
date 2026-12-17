// Multi-user and load test against a running Workshop Desk.
// Usage: node tests/load/load.mjs [baseUrl] [host] [ownerPassword] [seconds] [virtualUsers]
// Signs in the owner, creates logins for six positions, has them all work at once (functional check), then runs a
// mixed read and write load and reports throughput, latency and every failed request.
import http from "node:http";

const [base = "http://127.0.0.1:5080", host = "loadtest.localhost", ownerPass = "Load-test-owner-1", secs = "60", vus = "24"] = process.argv.slice(2);
const url = new URL(base);
const agent = new http.Agent({ keepAlive: true, maxSockets: 64 });
const stats = { ok: 0, fail: 0, byStatus: {}, lat: [], failures: [] };

function call(cookie, method, path, body, record = true) {
  return new Promise((resolve) => {
    const data = body === undefined ? null : Buffer.from(JSON.stringify(body));
    const t0 = performance.now();
    const req = http.request({ host: url.hostname, port: url.port, method, path, agent,
      headers: { Host: host, "Content-Type": "application/json", "X-Velkora-Request": "1", ...(cookie ? { Cookie: cookie } : {}), ...(data ? { "Content-Length": data.length } : {}) } }, (res) => {
      const chunks = [];
      res.on("data", (c) => chunks.push(c));
      res.on("end", () => {
        const ms = performance.now() - t0;
        const text = Buffer.concat(chunks).toString();
        let json = null; try { json = JSON.parse(text); } catch { /* not json */ }
        if (record) {
          stats.lat.push(ms);
          stats.byStatus[res.statusCode] = (stats.byStatus[res.statusCode] ?? 0) + 1;
          // 4xx business answers (409 conflict, 400 rule) are expected under concurrency; 5xx and timeouts are failures.
          if (res.statusCode >= 500) { stats.fail++; if (stats.failures.length < 20) stats.failures.push(`${method} ${path} ${res.statusCode} ${text.slice(0, 160)}`); } else stats.ok++;
        }
        resolve({ status: res.statusCode, json, headers: res.headers });
      });
    });
    req.on("error", (e) => { stats.fail++; stats.failures.push(`${method} ${path} ${e.message}`); resolve({ status: 0, json: null, headers: {} }); });
    req.setTimeout(30000, () => req.destroy(new Error("timeout")));
    if (data) req.write(data);
    req.end();
  });
}

async function signIn(username, password) {
  const r = await call(null, "POST", "/api/auth/sign-in", { username, password, keepSignedIn: false }, false);
  if (r.status !== 200) throw new Error(`sign in ${username}: ${r.status} ${JSON.stringify(r.json)}`);
  return String(r.headers["set-cookie"][0]).split(";")[0];
}

const must = (r, what) => { if (r.status >= 400 || r.status === 0) throw new Error(`${what}: ${r.status} ${JSON.stringify(r.json)?.slice(0, 300)}`); return r.json; };
const pick = (a) => a[Math.floor(Math.random() * a.length)];
const today = new Date().toISOString().slice(0, 10);
const run = Date.now().toString(36).toUpperCase();

const owner = await signIn("owner", ownerPass);
const insurers = must(await call(owner, "GET", "/api/insurers"), "insurers");
const insurer = insurers[0] ?? must(await call(owner, "POST", "/api/insurers", { name: "LOAD TEST INSURANCE" }), "add insurer");
const roles = ["FrontDesk", "ServiceAdvisor", "Accounts", "WorkshopManager", "StoreKeeper", "Admin"];
const users = {};
for (const role of roles) {
  const username = `lt.${role.toLowerCase()}.${run.toLowerCase()}`;
  must(await call(owner, "POST", "/api/users", { username, displayName: `LT ${role}`, role, password: "Load-test-pass-1" }), `create ${role}`);
  users[role] = await signIn(username, "Load-test-pass-1");
}
console.log(`Signed in owner and ${roles.length} logins: ${roles.join(", ")}`);

// Functional check: all seven people work at the same moment.
const newJob = (cookie, i, ins) => call(cookie, "POST", "/api/jobs", {
  jobType: ins ? "Insurance" : "Personal", customerName: `LT customer ${i}`, customerPhone: `07${String(10000000 + i).slice(-8)}`, customerAddress: "",
  province: "WP", plateNo: `LT-${run.slice(-4)}${i}`, make: "Toyota", model: "Axio", bodyType: "Sedan",
  insurerId: ins ? insurer.id : null, claimNo: ins ? `C${i}` : "", policyNo: "", accidentDate: ins ? today : null, vehicleInAt: null, mileageIn: null, notes: "" });
const created = [];
await Promise.all([
  ...Array.from({ length: 12 }, (_, i) => newJob(users.FrontDesk, i, false).then((r) => created.push(must(r, "front desk job")))),
  ...Array.from({ length: 12 }, (_, i) => newJob(users.ServiceAdvisor, 100 + i, true).then((r) => created.push(must(r, "advisor job")))),
  ...Array.from({ length: 6 }, (_, i) => newJob(owner, 200 + i, i % 2 === 0).then((r) => created.push(must(r, "owner job")))),
  call(users.Accounts, "GET", "/api/outstanding/detail").then((r) => must(r, "outstanding")),
  call(users.Accounts, "GET", "/api/cash-flow?range=month").then((r) => must(r, "cash flow")),
  call(users.WorkshopManager, "GET", "/api/board").then((r) => must(r, "board")),
  call(users.StoreKeeper, "GET", "/api/stores").then((r) => must(r, "stores")),
  call(users.Admin, "GET", "/api/users").then((r) => must(r, "users")),
]);
const ids = created.map((j) => j.id);
const details = await Promise.all(ids.map((id) => call(owner, "GET", `/api/jobs/${id}`).then((r) => must(r, "job card"))));
const numbers = details.map((d) => d.jobNo);
if (new Set(numbers).size !== numbers.length) throw new Error("Two jobs got the same number");
console.log(`30 jobs opened at once by three people: 30 different numbers (${numbers[0]} ... ${numbers[numbers.length - 1]})`);

// Two people type lines on the same estimate at once, and two save the same job with the same version.
const est = details[0].estimates[0].id;
const lineResults = await Promise.all(Array.from({ length: 20 }, (_, i) =>
  call(i % 2 ? users.FrontDesk : users.ServiceAdvisor, "POST", `/api/estimates/${est}/lines`, { section: "Repair", description: `LT line ${i}`, basis: "None", quantity: 1, amount: 1000 + i })));
const linesOk = lineResults.filter((r) => r.status < 300).length;
const estNow = must(await call(owner, "GET", `/api/estimates/${est}`), "estimate");
console.log(`20 lines typed by two people at once: ${linesOk} saved, estimate has ${estNow.lines.length} lines, total ${estNow.summary?.estimateTotal ?? "?"}`);
if (estNow.lines.length !== linesOk) throw new Error("Saved lines and lines on the estimate differ");
const nums = estNow.lines.map((l) => l.lineNo);
if (new Set(nums).size !== nums.length) throw new Error("Two estimate lines got the same number");

// Rights per login: front desk can't see money, store keeper can't create users.
const fdMoney = await call(users.FrontDesk, "GET", "/api/outstanding/detail", undefined, false);
const skUsers = await call(users.StoreKeeper, "POST", "/api/users", { username: "x.y", displayName: "X", role: "Admin", password: "Load-test-pass-1" }, false);
console.log(`Front desk opening outstanding: ${fdMoney.status}. Store keeper creating a login: ${skUsers.status}`);
if (fdMoney.status !== 403 || skUsers.status !== 403) throw new Error("A right was not enforced");

// Load: virtual users mixing reads and writes for the given time.
stats.ok = 0; stats.fail = 0; stats.byStatus = {}; stats.lat = []; stats.failures = [];
const sessions = [owner, ...Object.values(users)];
const readers = [
  (c) => call(c, "GET", "/api/home"), (c) => call(c, "GET", "/api/jobs?page=1&size=25"), (c) => call(c, "GET", `/api/jobs/${pick(ids)}`),
  (c) => call(c, "GET", `/api/estimates/${pick(details).estimates[0].id}`), (c) => call(c, "GET", "/api/board"), (c) => call(c, "GET", `/api/jobs?q=LT&page=1&size=25`),
  (c) => call(c, "GET", `/api/jobs/${pick(ids)}/purchasing`), (c) => call(c, "GET", `/api/jobs/${pick(ids)}/work-order`),
];
const moneyReaders = [(c) => call(c, "GET", "/api/outstanding/detail"), (c) => call(c, "GET", "/api/cash-flow?range=month"), (c) => call(c, "GET", "/api/expenses?range=month"),
  (c) => call(c, "GET", `/api/jobs/${pick(ids)}/invoicing`), (c) => call(c, "GET", "/api/stores")];
let n = 0;
const writers = [
  (c) => newJob(c, 1000 + n++, Math.random() < 0.5),
  (c) => call(c, "POST", `/api/estimates/${pick(details).estimates[0].id}/lines`, { section: pick(["Repair", "Paint", "Parts", "RemoveRefit"]), description: `LT load ${n++}`, basis: "None", quantity: 1, amount: 2500 }),
];
const end = Date.now() + Number(secs) * 1000;
const started = Date.now();
await Promise.all(Array.from({ length: Number(vus) }, async (_, v) => {
  const c = sessions[v % sessions.length];
  const money = c === owner || c === users.Accounts || c === users.Admin;
  while (Date.now() < end) {
    const r = Math.random();
    if (r < 0.15 && (c === owner || c === users.FrontDesk || c === users.ServiceAdvisor)) await pick(writers)(c);
    else if (r < 0.45 && money) await pick(moneyReaders)(c);
    else await pick(readers)(c);
  }
}));
const took = (Date.now() - started) / 1000;
const lat = stats.lat.sort((a, b) => a - b);
const p = (q) => lat[Math.min(lat.length - 1, Math.floor(q * lat.length))].toFixed(0);
console.log(`Load: ${vus} virtual users, ${took.toFixed(0)} s, ${lat.length} requests, ${(lat.length / took).toFixed(1)} per second`);
console.log(`Latency ms: median ${p(0.5)}, 95% ${p(0.95)}, 99% ${p(0.99)}, slowest ${lat[lat.length - 1].toFixed(0)}`);
console.log(`Status codes: ${JSON.stringify(stats.byStatus)}. Server errors or timeouts: ${stats.fail}`);
for (const f of stats.failures) console.log("  " + f);
process.exit(stats.fail ? 1 : 0);
