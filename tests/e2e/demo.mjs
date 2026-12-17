// Screenshots of the demo garage, including the sign in page and signing out.
import puppeteer from "puppeteer-core";
const b = await puppeteer.launch({ executablePath: "/usr/bin/google-chrome", headless: true, args: ["--no-sandbox", "--host-resolver-rules=MAP *.localhost 127.0.0.1"] });
const p = await b.newPage(); await p.setViewport({ width: 1440, height: 900 });
const base = "http://demo.localhost:5080";
const user = process.env.U ?? "owner", pass = process.env.P ?? "DemoOwner#2026";
await p.goto(base + "/invoices", { waitUntil: "networkidle0" });
console.log("before sign in:", new URL(p.url()).pathname + new URL(p.url()).search);
await p.screenshot({ path: "shots/demo-signin.png" });
await p.type("#u", user); await p.type("#p", pass); await p.click("button.btn.pri"); await p.waitForSelector(".rail");
console.log("after sign in:", new URL(p.url()).pathname);
for (const [n, u] of process.argv.slice(2).map((x) => x.split("="))) {
  await p.goto(base + u, { waitUntil: "networkidle0" }); await new Promise((r) => setTimeout(r, 500));
  await p.screenshot({ path: `shots/demo-${n}.png` });
}
await p.click("button.me"); await p.waitForSelector(".menu-item");
await Promise.all([p.waitForNavigation({ waitUntil: "networkidle0" }), p.click(".menu-item")]);
console.log("after sign out:", new URL(p.url()).pathname);
await p.goBack({ waitUntil: "networkidle0" }).catch(() => undefined);
await new Promise((r) => setTimeout(r, 2500));
console.log("back button after sign out:", new URL(p.url()).pathname, (await p.$(".rail")) ? "SHOWS APP" : "no app");
await b.close();
