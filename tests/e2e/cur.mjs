import puppeteer from "puppeteer-core";
const b = await puppeteer.launch({ executablePath: "/usr/bin/google-chrome", headless: true, args: ["--no-sandbox", "--host-resolver-rules=MAP *.localhost 127.0.0.1"] });
const p = await b.newPage(); await p.setViewport({ width: 1440, height: 900 });
const base = "http://greenauto.localhost:5080";
await p.goto(base, { waitUntil: "networkidle0" });
await p.type("#u", "owner"); await p.type("#p", "GreenAuto#2026"); await p.click("button.btn.pri"); await p.waitForSelector(".rail");
for (const [n, u] of (process.argv[2] ? process.argv.slice(2).map(x => x.split("=")) : [["home","/"],["jobs","/jobs"],["newjob","/jobs/new"],["estimate","/jobs/2/estimate"],["workorder","/jobs/2/work-order"],["panels","/jobs/2/panels"]])) {
  await p.goto(base + u, { waitUntil: "networkidle0" }); await new Promise(r => setTimeout(r, 500));
  await p.screenshot({ path: `shots/cur-${n}.png` });
}
await b.close();
