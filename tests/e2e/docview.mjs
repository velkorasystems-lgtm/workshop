// Uploads a test image to job 1 of the demo garage, opens it from the job card and checks it shows inside the app.
import puppeteer from "puppeteer-core";
const b = await puppeteer.launch({ executablePath: "/usr/bin/google-chrome", headless: true, args: ["--no-sandbox", "--host-resolver-rules=MAP *.localhost 127.0.0.1"] });
const p = await b.newPage(); await p.setViewport({ width: 1440, height: 900 });
const base = "http://demo.localhost:5080";
await p.goto(base + "/sign-in", { waitUntil: "networkidle0" });
await p.type("#u", "owner"); await p.type("#p", "DemoOwner#2026"); await p.click("button.btn.pri"); await p.waitForSelector(".rail");
const up = await p.evaluate(async () => {
  const c = document.createElement("canvas"); c.width = 640; c.height = 400; const g = c.getContext("2d");
  g.fillStyle = "#3D7A1C"; g.fillRect(0, 0, 640, 400); g.fillStyle = "#fff"; g.font = "40px sans-serif"; g.fillText("Test photo", 200, 210);
  const blob = await new Promise((r) => c.toBlob(r, "image/png"));
  const types = await (await fetch("/api/settings/document-types")).json();
  const fd = new FormData(); fd.append("documentTypeId", String(types[0].id)); fd.append("file", blob, "front-damage.png");
  const r = await fetch("/api/jobs/1/documents", { method: "POST", body: fd, headers: { "X-Velkora-Request": "1" } });
  return r.status;
});
console.log("upload", up);
const pagesBefore = (await b.pages()).length;
await p.goto(base + "/jobs/1", { waitUntil: "networkidle0" });
const tabs = await p.$$("button, a");
for (const t of tabs) { const txt = await t.evaluate((e) => e.textContent?.trim()); if (txt?.startsWith("Photos")) { await t.click(); break; } }
await new Promise((r) => setTimeout(r, 600));
await p.click(".linkbtn"); await new Promise((r) => setTimeout(r, 1200));
const img = await p.$eval(".modal img, [role=dialog] img", (e) => ({ ok: e.complete && e.naturalWidth > 0, src: e.src.slice(0, 5) })).catch(() => null);
console.log("viewer image", JSON.stringify(img), "tabs", pagesBefore, "->", (await b.pages()).length);
await p.screenshot({ path: "shots/demo-docview.png" });
await b.close();
