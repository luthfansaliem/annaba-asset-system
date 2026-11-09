#!/usr/bin/env node
/** Takes the screenshots used in docs/asset-management/12-demo-and-positioning.md from a running, seeded instance.
 *  DEMO_BASE_URL=http://localhost:3101 DEMO_EMAIL=... DEMO_PASSWORD=... node scripts/capture-demo.mjs */
import { chromium } from "@playwright/test";
import { mkdirSync } from "node:fs";

const BASE = (process.env.DEMO_BASE_URL ?? "http://localhost:3101").replace(/\/$/, "");
const out = "docs/asset-management/demo"; mkdirSync(out, { recursive: true });
const browser = await chromium.launch(); const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: "en-GB", timezoneId: "Asia/Jakarta" }); const page = await ctx.newPage();
await page.goto(BASE + "/login");
await page.getByLabel("Email").fill(process.env.DEMO_EMAIL); await page.getByPlaceholder("Enter your password").fill(process.env.DEMO_PASSWORD);
await page.getByRole("button", { name: /^sign in$/i }).click(); await page.waitForURL(/dashboard/);

const shots = [
  ["01-dashboard", "/dashboard", null], ["02-register", "/assets", null], ["03-analytics-register", "/assets/analytics", null], ["04-analytics-custody", "/assets/analytics", "Custody"],
  ["05-analytics-stocktake", "/assets/analytics", "Stocktake"], ["06-maintenance-analytics", "/maintenance/analytics", null], ["07-finance-analytics", "/finance/analytics", null], ["08-fiscal", "/finance/fiscal", null],
  ["09-stocktakes", "/assets/stocktakes", null], ["10-integrations", "/admin/integrations", null], ["11-reports", "/reports", null],
];
for (const [name, path, tab] of shots) {
  await page.goto(BASE + path); await page.waitForLoadState("networkidle");
  if (tab) { await page.getByRole("tab", { name: tab }).click(); await page.waitForLoadState("networkidle"); }
  await page.waitForTimeout(600);
  await page.screenshot({ path: `${out}/${name}.png`, fullPage: name.includes("dashboard") || name.includes("analytics") });
  console.log("captured", name);
}
// one asset with finance, custody and files
await page.goto(BASE + "/assets"); await page.waitForLoadState("networkidle");
await page.getByRole("link", { name: /^IT-/ }).first().click(); await page.waitForLoadState("networkidle"); await page.waitForTimeout(500);
await page.screenshot({ path: `${out}/12-asset-detail.png` });
await page.getByRole("tab", { name: "Finance" }).click(); await page.waitForTimeout(800); await page.screenshot({ path: `${out}/13-asset-finance.png`, fullPage: true });
await browser.close();
