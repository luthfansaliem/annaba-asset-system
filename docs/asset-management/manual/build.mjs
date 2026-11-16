#!/usr/bin/env node
/**
 * Membangun Panduan-Pengguna-Annaba-Asset.pdf dari panduan.html + panduan.css + img/.
 *   node docs/asset-management/manual/build.mjs
 * Nomor halaman di daftar isi dihitung otomatis: tiap bab dirender sendiri untuk mengetahui jumlah halamannya.
 */
import { chromium } from "@playwright/test";
import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const dir = dirname(fileURLToPath(import.meta.url));
const src = pathToFileURL(join(dir, "panduan.html")).href;
const out = join(dir, "Panduan-Pengguna-Annaba-Asset.pdf");
const pdfOptions = { format: "A4", printBackground: true, preferCSSPageSize: true };
const countPages = (buf) => (buf.toString("latin1").match(/\/Type\s*\/Page(?![a-zA-Z])/g) ?? []).length;

const browser = await chromium.launch();
const page = await browser.newPage();
const load = async () => { await page.goto(src); await page.evaluate(() => Promise.all([...document.images].map((i) => i.decode().catch(() => {})))); };

// 1. jumlah halaman daftar isi dan tiap bab
await load();
const chapters = await page.evaluate(() => [...document.querySelectorAll(".chapter")].map((c) => c.dataset.ch));
const only = async (selector) => {
  await load();
  await page.evaluate((sel) => { const keep = document.querySelector(sel); for (const el of [...document.body.children]) if (el !== keep) el.remove(); }, selector);
  return countPages(await page.pdf(pdfOptions));
};
let next = 1 /* cover */ + (await only(".toc")) + 1;
const start = {};
for (const ch of chapters) { start[ch] = next; next += await only(`.chapter[data-ch="${ch}"]`); }

// 2. isi nomor halaman, lalu render lengkap
await load();
await page.evaluate((s) => { for (const el of document.querySelectorAll("[data-toc]")) el.textContent = s[el.dataset.toc] ?? ""; }, start);
const pdf = await page.pdf(pdfOptions);
writeFileSync(out, pdf);
await browser.close();
const total = countPages(pdf);
console.log(`${out}\n${total} halaman (perkiraan ${next - 1}); bab mulai di:`, start);
if (total !== next - 1) { console.error("Jumlah halaman tidak cocok dengan daftar isi."); process.exit(1); }
