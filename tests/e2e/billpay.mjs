// Pays a shop bill from the Expenses page and checks a printout opens in the same tab.
import puppeteer from "puppeteer-core";
const b = await puppeteer.launch({ executablePath: "/usr/bin/google-chrome", headless: true, args: ["--no-sandbox", "--host-resolver-rules=MAP *.localhost 127.0.0.1"] });
const p = await b.newPage(); await p.setViewport({ width: 1440, height: 900 });
const base = "http://demo.localhost:5080";
await p.goto(base + "/expenses", { waitUntil: "networkidle0" });
await p.type("#u", "accounts"); await p.type("#p", "Demo#2026desk"); await p.click("button.btn.pri"); await p.waitForSelector(".rail");
await p.waitForSelector(".methodbtn");
const btns = await p.$$(".methodbtn");
for (const x of btns) if ((await x.evaluate((e) => e.textContent)) === "Bill") await x.click();
await p.waitForFunction(() => [...document.querySelectorAll("select option")].some((o) => o.textContent.includes("bill ")));
const value = await p.$eval("select", (s) => [...s.options].find((o) => o.textContent.includes("bill "))?.value);
await p.select("select", value);
await new Promise((r) => setTimeout(r, 300));
await p.screenshot({ path: "shots/demo-billpay.png" });
const url1 = p.url();
const pay = await p.$$("button.btn.pri.big");
await pay[0].click(); await new Promise((r) => setTimeout(r, 1200));
console.log("still on", new URL(p.url()).pathname, url1 === p.url() ? "(same page)" : "(moved)");
console.log("toast", await p.$eval(".toast, .toasts", (e) => e.textContent).catch(() => "none"));
await p.goto(base + "/jobs/3/work-order", { waitUntil: "networkidle0" });
const n = (await b.pages()).length;
for (const x of await p.$$("button")) if ((await x.evaluate((e) => e.textContent))?.includes("Print work order")) { await x.click(); break; }
await new Promise((r) => setTimeout(r, 1500));
console.log("print:", new URL(p.url()).pathname, "tabs", n, "->", (await b.pages()).length);
for (const x of await p.$$("button")) if ((await x.evaluate((e) => e.textContent))?.includes("Back")) { await x.click(); break; }
await new Promise((r) => setTimeout(r, 800));
console.log("back to:", new URL(p.url()).pathname);
await b.close();
