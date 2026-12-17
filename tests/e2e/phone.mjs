import puppeteer from "puppeteer-core";
const b = await puppeteer.launch({ executablePath: "/usr/bin/google-chrome", headless: true, args: ["--no-sandbox"] });
const p = await b.newPage(); await p.setViewport({ width: 390, height: 844, deviceScaleFactor: 2, isMobile: true, hasTouch: true });
const base = "http://greenauto.localhost:5080";
await p.goto(base, { waitUntil: "networkidle0" });
await p.type("#u", process.argv[2] ?? "ruwan"); await p.type("#p", process.argv[3] ?? "Ruwan#2026pass"); await p.click("button.btn.pri"); await p.waitForSelector(".top");
await new Promise(r => setTimeout(r, 800));
await p.screenshot({ path: `shots/phone-${process.argv[2] ?? "ruwan"}-1.png` });
const first = await p.$(".myjob");
if (first) { await first.click(); await new Promise(r => setTimeout(r, 900)); await p.screenshot({ path: `shots/phone-${process.argv[2] ?? "ruwan"}-2.png` }); }
await b.close();
