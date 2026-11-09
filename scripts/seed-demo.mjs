#!/usr/bin/env node
/**
 * Fills an Annaba Asset organisation with realistic DEMO data through the normal API, so every screen, chart and report has something to show
 * (register, custody, stocktakes, maintenance, depreciation incl. closed months and a correction, fiscal groups, disposals, analytics).
 *
 *   DEMO_BASE_URL=https://asset.annabadigital.io DEMO_EMAIL=you@example.com DEMO_PASSWORD='...' node scripts/seed-demo.mjs
 *
 * - Uses a Super Admin (or any role holding the permissions below). The account must not have two-step verification switched on while this runs
 *   (the script cannot type an authenticator code); switch it on again afterwards.
 * - Nothing is deleted or overwritten. It refuses to run twice (it looks for its own first category) unless DEMO_FORCE=1.
 * - Assets cannot be deleted in Annaba Asset (only archived), so run this in a demo organisation, or before real data goes in.
 * - Safe to read: every request is listed on screen; the password is only sent to the sign-in and re-confirm endpoints.
 * - Optional afterwards: scripts/demo-backdate.sql spreads the creation dates over the last 12 months so the "per month" charts have a shape.
 */
const BASE = (process.env.DEMO_BASE_URL ?? "http://localhost:3100").replace(/\/$/, "");
const EMAIL = process.env.DEMO_EMAIL; const PASSWORD = process.env.DEMO_PASSWORD;
if (!EMAIL || !PASSWORD) { console.error("Set DEMO_EMAIL and DEMO_PASSWORD (and DEMO_BASE_URL)."); process.exit(2); }

let cookie = ""; let csrf = "";
const origin = new URL(BASE).origin;
const log = (...a) => console.log(...a);

async function raw(method, path, body) {
  const headers = { Origin: origin, "Content-Type": "application/json" };
  if (cookie) headers.Cookie = cookie;
  if (csrf && method !== "GET") headers["X-CSRF-Token"] = csrf;
  const res = await fetch(BASE + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body), redirect: "manual" });
  const set = res.headers.getSetCookie?.() ?? [];
  for (const c of set) { const kv = c.split(";")[0]; const [k, v] = [kv.slice(0, kv.indexOf("=")), kv.slice(kv.indexOf("=") + 1)]; if (/sid$/i.test(k)) cookie = v ? `${k}=${v}` : ""; }
  const text = await res.text(); let json; try { json = text ? JSON.parse(text) : undefined; } catch { json = undefined; }
  return { status: res.status, json, text };
}
async function reauth() { const r = await raw("POST", "/api/auth/reauth", { password: PASSWORD }); if (r.status >= 300) throw new Error("Re-confirming the password failed (" + r.status + ")."); }
async function api(method, path, body, { soft = false, quiet = false } = {}) {
  let r = await raw(method, path, body);
  if (r.status === 403 && r.json?.error?.code === "reauth_required") { await reauth(); r = await raw(method, path, body); }
  if (r.status === 403 && /csrf/i.test(r.json?.error?.message ?? "")) { csrf = (await raw("GET", "/api/auth/csrf")).json.token; r = await raw(method, path, body); }
  if (r.status >= 300) {
    const msg = `${method} ${path} → ${r.status} ${r.json?.error?.message ?? r.text.slice(0, 160)} ${JSON.stringify(r.json?.error?.fields ?? "")}`;
    if (soft) { if (!quiet) log("   (skipped) " + msg); return undefined; } throw new Error(msg);
  }
  return r.json ?? {}; // an empty answer (204) still means it worked
}

// small deterministic random so a re-run looks the same
let seed = 20261109; const rnd = () => (seed = (seed * 1664525 + 1013904223) % 4294967296) / 4294967296;
const pick = (a) => a[Math.floor(rnd() * a.length)]; const between = (a, b) => Math.round(a + rnd() * (b - a));
const today = new Date(); const iso = (d) => d.toISOString().slice(0, 10);
const addDays = (d, n) => new Date(d.getTime() + n * 86400000); const monthsAgo = (n, day = 5) => new Date(Date.UTC(today.getUTCFullYear(), today.getUTCMonth() - n, day));

async function main() {
  log(`Signing in to ${BASE} as ${EMAIL}…`);
  csrf = (await raw("GET", "/api/auth/csrf")).json?.token ?? "";
  const login = await raw("POST", "/api/auth/login", { email: EMAIL, password: PASSWORD });
  if (login.status >= 300) throw new Error("Sign-in failed: " + (login.json?.error?.message ?? login.status));
  if (login.json?.mfaRequired || login.json?.requiresMfa || login.json?.state === "mfa_required") throw new Error("This account has two-step verification on. Switch it off for the run (or use another admin), then try again.");
  csrf = (await raw("GET", "/api/auth/csrf")).json?.token ?? csrf;
  const me = await api("GET", "/api/auth/me"); log("Signed in as", me.user?.name ?? me.name ?? EMAIL);
  const myId = me.user?.id ?? me.id;

  const existing = await api("GET", "/api/asset-categories");
  if (existing.some((c) => c.name === "Laptop & Komputer") && process.env.DEMO_FORCE !== "1") throw new Error("Demo data seems to be here already (category 'Laptop & Komputer' exists). Set DEMO_FORCE=1 to add again.");

  // ───────── master data ─────────
  log("\n[1/9] Categories, locations, cost centers, vendors, models");
  const cat = {};
  const cats = [
    ["Laptop & Komputer", "IT", 36, false, [{ key: "ram_gb", label: "RAM (GB)", type: "number", required: false }, { key: "processor", label: "Prosesor", type: "text", required: false }]],
    ["Perangkat Jaringan", "NET", 48, false, [{ key: "ip", label: "Alamat IP", type: "text", required: false }]],
    ["Kendaraan", "VEH", 96, true, [{ key: "plat", label: "Nomor polisi", type: "text", required: true }, { key: "bbm", label: "Bahan bakar", type: "select", required: false, options: ["Bensin", "Solar", "Listrik"] }]],
    ["Mesin Produksi", "MCH", 120, true, [{ key: "kapasitas", label: "Kapasitas (unit/jam)", type: "number", required: false }]],
    ["Furnitur", "FUR", 96, false, []], ["Peralatan Kantor", "OFC", 48, false, []], ["Bangunan", "BLD", 240, false, []],
  ];
  for (const [name, prefix, life, maint, fields] of cats) cat[name] = (await api("POST", "/api/asset-categories", { name, codePrefix: prefix, defaultUsefulLifeMonths: life, requiresMaintenance: maint, customFields: fields })).id;
  const loc = {};
  const hq = (await api("POST", "/api/locations", { code: "HQ", name: "Kantor Pusat Jakarta", type: "Gedung" })).id; loc.hq = hq;
  for (const [code, name] of [["HQ-L1", "Lantai 1 (Resepsionis)"], ["HQ-L2", "Lantai 2 (Operasional)"], ["HQ-SR", "Ruang Server"]]) loc[code] = (await api("POST", "/api/locations", { code, name, type: "Ruang", parentId: hq })).id;
  loc.gudang = (await api("POST", "/api/locations", { code: "GDG", name: "Gudang Bekasi", type: "Gudang" })).id;
  const pabrik = (await api("POST", "/api/locations", { code: "PBK", name: "Pabrik Cikarang", type: "Pabrik" })).id; loc.pabrik = pabrik;
  for (const [code, name] of [["PBK-A", "Lini Produksi A"], ["PBK-B", "Lini Produksi B"]]) loc[code] = (await api("POST", "/api/locations", { code, name, type: "Lini", parentId: pabrik })).id;
  const cc = {};
  for (const [code, name] of [["OPS", "Operasional"], ["IT", "Teknologi Informasi"], ["PRD", "Produksi"], ["LOG", "Logistik"], ["GEN", "Umum & Pengadaan"]]) cc[code] = (await api("POST", "/api/cost-centers", { code, name })).id;
  const vendors = [];
  for (const [name, contact, email] of [["PT Dunia Komputindo", "Rina", "sales@duniakomputindo.example"], ["CV Mitra Jaringan", "Budi", "info@mitrajaringan.example"], ["PT Astra Otomotif Demo", "Sari", "fleet@astra-demo.example"], ["PT Teknik Presisi", "Hendra", "service@teknikpresisi.example"], ["Toko Furnitur Jaya", "Lina", "order@furniturjaya.example"]])
    vendors.push((await api("POST", "/api/vendors", { name, contactName: contact, email })).id);
  const models = {};
  for (const [c, brand, name] of [["Laptop & Komputer", "Lenovo", "ThinkPad T14"], ["Laptop & Komputer", "Dell", "Latitude 5440"], ["Laptop & Komputer", "Apple", "MacBook Air M2"], ["Perangkat Jaringan", "Cisco", "Catalyst 9200"], ["Perangkat Jaringan", "Ubiquiti", "UniFi U6 Pro"],
    ["Kendaraan", "Toyota", "Avanza"], ["Kendaraan", "Mitsubishi", "L300"], ["Mesin Produksi", "Haas", "VF-2 CNC"], ["Mesin Produksi", "Atlas Copco", "GA 37 Compressor"]])
    models[name] = (await api("POST", "/api/asset-models", { categoryId: cat[c], brand, name })).id;

  // ───────── assets ─────────
  log("\n[2/9] Assets (about 80, with costs, warranties, serial numbers, parts)");
  const made = []; // {id, tag, cat, cost, acquired}
  async function asset(name, c, cost, acquired, extra = {}) {
    const a = await api("POST", "/api/assets", {
      name, categoryId: cat[c], status: "InStock", acquisitionCost: cost, currency: "IDR", acquisitionDate: iso(acquired), warrantyUntil: extra.warranty ?? iso(addDays(acquired, 365 * between(1, 3))),
      serialNo: extra.serial ?? `${c.slice(0, 2).toUpperCase()}${between(100000, 999999)}`, locationId: extra.loc, costCenterId: extra.cc, vendorId: extra.vendor, modelId: extra.model, parentAssetId: extra.parent, customFields: extra.fields ?? {},
    });
    const row = { id: a.id, tag: a.tag, c, cost, acquired, name, version: a.version }; made.push(row); return row;
  }
  for (let i = 0; i < 28; i++) { const m = pick(["Lenovo ThinkPad T14", "Dell Latitude 5440", "MacBook Air M2"]); const mm = m.startsWith("Len") ? "ThinkPad T14" : m.startsWith("Dell") ? "Latitude 5440" : "MacBook Air M2";
    await asset(`${m} #${i + 1}`, "Laptop & Komputer", between(11, 26) * 1_000_000, monthsAgo(between(1, 40)), { loc: pick([loc["HQ-L1"], loc["HQ-L2"]]), cc: cc.IT, vendor: vendors[0], model: models[mm], fields: { ram_gb: pick([8, 16, 32]), processor: m.startsWith("Mac") ? "Apple M2" : pick(["Core i5", "Core i7"]) } }); }
  for (let i = 0; i < 8; i++) await asset(`${i % 2 ? "Switch Catalyst 9200" : "Access Point UniFi U6 Pro"} #${i + 1}`, "Perangkat Jaringan", between(4, 38) * 1_000_000, monthsAgo(between(3, 36)), { loc: i % 2 ? loc["HQ-SR"] : loc["HQ-L2"], cc: cc.IT, vendor: vendors[1], model: models[i % 2 ? "Catalyst 9200" : "UniFi U6 Pro"], fields: { ip: `10.10.${i}.${between(2, 250)}` } });
  const vehicles = [];
  for (let i = 0; i < 6; i++) vehicles.push(await asset(i < 4 ? `Toyota Avanza B ${1000 + i * 37} DEM` : `Mitsubishi L300 B ${9000 + i} DEM`, "Kendaraan", i < 4 ? between(210, 260) * 1_000_000 : between(270, 320) * 1_000_000, monthsAgo(between(6, 44)), { loc: loc.gudang, cc: cc.LOG, vendor: vendors[2], model: models[i < 4 ? "Avanza" : "L300"], fields: { plat: `B ${1000 + i * 37} DEM`, bbm: i < 4 ? "Bensin" : "Solar" } }));
  const machines = [];
  for (const [n, m, cost, where] of [["Mesin CNC Haas VF-2 — Lini A", "VF-2 CNC", 1_850_000_000, loc["PBK-A"]], ["Mesin CNC Haas VF-2 — Lini B", "VF-2 CNC", 1_790_000_000, loc["PBK-B"]], ["Kompresor Atlas Copco GA 37", "GA 37 Compressor", 420_000_000, loc["PBK-A"]], ["Kompresor Atlas Copco GA 37 (cadangan)", "GA 37 Compressor", 395_000_000, loc["PBK-B"]]])
    machines.push(await asset(n, "Mesin Produksi", cost, monthsAgo(between(10, 42)), { loc: where, cc: cc.PRD, vendor: vendors[3], model: models[m], fields: { kapasitas: between(40, 120) } }));
  // komponen: spindle dan panel kontrol sebagai bagian dari mesin CNC
  await asset("Spindle Motor 12k RPM (Lini A)", "Mesin Produksi", 145_000_000, monthsAgo(14), { loc: loc["PBK-A"], cc: cc.PRD, vendor: vendors[3], parent: machines[0].id });
  await asset("Panel Kontrol Haas NGC (Lini A)", "Mesin Produksi", 88_000_000, monthsAgo(14), { loc: loc["PBK-A"], cc: cc.PRD, vendor: vendors[3], parent: machines[0].id });
  for (let i = 0; i < 20; i++) await asset(pick(["Meja kerja", "Kursi ergonomis", "Lemari arsip", "Meja rapat"]) + ` #${i + 1}`, "Furnitur", between(1, 9) * 1_000_000, monthsAgo(between(2, 46)), { loc: pick([loc["HQ-L1"], loc["HQ-L2"], loc.gudang]), cc: cc.GEN, vendor: vendors[4] });
  for (let i = 0; i < 10; i++) await asset(pick(["Printer multifungsi", "Proyektor", "Mesin hitung uang", "Dispenser"]) + ` #${i + 1}`, "Peralatan Kantor", between(1, 18) * 1_000_000, monthsAgo(between(1, 30)), { loc: pick([loc["HQ-L1"], loc["HQ-L2"]]), cc: cc.GEN, vendor: vendors[0] });
  const gedung = await asset("Gedung Kantor Pusat (renovasi lantai 2)", "Bangunan", 3_400_000_000, monthsAgo(30), { loc: loc.hq, cc: cc.GEN });
  log(`   ${made.length} assets`);

  // ───────── custody ─────────
  log("\n[3/9] Custody (hand-outs, a transfer)");
  const people = await api("GET", "/api/assets/holders", undefined, { soft: true }) ?? [];
  const holders = people.length ? people : [{ id: myId, name: "me" }];
  const laptops = made.filter((m) => m.c === "Laptop & Komputer");
  const issued = [];
  const handOutCount = holders.length > 1 ? 18 : 5; // invite colleagues first (Users → Add User) to see custody spread over people
  for (let i = 0; i < Math.min(handOutCount, laptops.length); i++) {
    const a = laptops[i]; const h = holders[i % holders.length];
    const cur = await api("GET", `/api/assets/${a.id}`);
    const r = await api("POST", `/api/assets/${a.id}/check-out`, { holderUserId: h.id, condition: pick(["Good", "Good", "Fair"]), note: "Untuk pekerjaan harian", dueDate: i % 3 === 0 ? iso(addDays(today, between(3, 40))) : null, version: cur.version }, { soft: true });
    if (r) issued.push({ ...a, holder: h.id });
  }
  log(`   ${issued.length} assets handed out to ${holders.length} ${holders.length === 1 ? "person (you; invite colleagues and run again with DEMO_FORCE=1 only on a throw-away organisation, or use Transfer in the demo)" : "people"}`);
  if (issued.length > 2 && holders.length > 1) { const a = issued[0]; const cur = await api("GET", `/api/assets/${a.id}`); await api("POST", `/api/assets/${a.id}/transfer`, { toUserId: holders[(holders.findIndex((h) => h.id === a.holder) + 1) % holders.length].id, note: "Pindah tim", version: cur.version }, { soft: true }); }
  if (holders.length < 2) log("   (no transfer made: there is only one person in this organisation; invite a colleague and show Transfer live)");
  for (const a of issued.slice(2, 4)) { const cur = await api("GET", `/api/assets/${a.id}`); await api("POST", `/api/assets/${a.id}/check-in`, { condition: "Good", version: cur.version }, { soft: true }); }

  // ───────── finance ─────────
  log("\n[4/9] Finance: policies, monthly run, closed months, a correction, tax groups");
  const policies = [["Laptop & Komputer", 36, "IT"], ["Perangkat Jaringan", 48, "NET"], ["Kendaraan", 96, "VEH"], ["Mesin Produksi", 120, "MCH"], ["Furnitur", 96, "FUR"], ["Peralatan Kantor", 48, "OFC"], ["Bangunan", 240, "BLD"]];
  const fiscalOf = { "Laptop & Komputer": "Group1", "Perangkat Jaringan": "Group1", "Peralatan Kantor": "Group1", Kendaraan: "Group2", Furnitur: "Group2", "Mesin Produksi": "Group2", Bangunan: "BuildingPermanent" };
  await api("PUT", "/api/finance/settings", { capitalizationThreshold: 2_000_000, defaultMethod: "StraightLine" }, { soft: true });
  let policed = 0;
  for (const a of made) {
    const [, life] = policies.find((p) => p[0] === a.c); if (a.cost < 2_000_000) continue;
    const start = `${iso(a.acquired).slice(0, 7)}-01`; const method = a.c === "Mesin Produksi" || a.c === "Kendaraan" ? "DecliningBalance" : "StraightLine";
    const ok = await api("PUT", `/api/assets/${a.id}/finance`, { method, usefulLifeMonths: life, residualValue: Math.round(a.cost * (a.c === "Bangunan" ? 0.1 : 0.05)), start }, { soft: true });
    if (ok) { policed++; await api("PUT", `/api/assets/${a.id}/finance/fiscal`, { group: fiscalOf[a.c], method: fiscalOf[a.c].startsWith("Building") ? "StraightLine" : (a.c === "Mesin Produksi" || a.c === "Kendaraan" ? "DecliningBalance" : "StraightLine") }, { soft: true }); }
  }
  log(`   ${policed} assets have a depreciation policy`);
  const run = await api("POST", "/api/finance/depreciation/run", { period: `${iso(today).slice(0, 7)}-01` }, { soft: true }); log("   depreciation run:", JSON.stringify(run));
  const periods = (await api("GET", "/api/finance/periods", undefined, { soft: true })) ?? [];
  const toClose = periods.filter((p) => p.status === "Open" && p.period.slice(0, 7) < iso(today).slice(0, 7)).map((p) => p.period).sort();
  let closed = 0; for (const p of toClose) { if (await api("POST", `/api/finance/periods/${p}/close`, undefined, { soft: true }) !== undefined) closed++; }
  log(`   ${closed} past months closed`);
  const v = vehicles[0]; if (v && toClose.length) await api("POST", `/api/assets/${v.id}/finance/adjustments`, { correctsPeriod: toClose[toClose.length - 1], amount: 1_250_000, reason: "Biaya pengiriman unit baru terlambat dicatat" }, { soft: true });

  // ───────── maintenance ─────────
  log("\n[5/9] Maintenance: work orders (open, in progress, finished with costs) and schedules");
  const wo = [];
  for (const [i, m] of [...machines, ...vehicles.slice(0, 4)].entries()) {
    const w = await api("POST", "/api/work-orders", { assetId: m.id, title: pick(["Servis berkala", "Ganti oli dan filter", "Kalibrasi", "Perbaikan bunyi tidak normal", "Pengecekan rem"]), description: "Dibuat untuk demo", priority: pick(["Medium", "High", "Low"]), dueDate: iso(addDays(today, between(2, 25))), assignedTo: myId, checklist: ["Periksa kondisi", "Lakukan pekerjaan", "Uji hasil"] }, { soft: true });
    if (w) wo.push({ id: w.id, m, i });
  }
  for (const [k, w] of wo.entries()) {
    if (k % 3 === 2) continue; // biarkan terbuka
    await api("POST", `/api/work-orders/${w.id}/start`, undefined, { soft: true });
    if (k % 3 === 0) {
      await api("PUT", `/api/work-orders/${w.id}/checklist`, { steps: ["Periksa kondisi", "Lakukan pekerjaan", "Uji hasil"].map((text) => ({ text, done: true })) }, { soft: true });
      await api("POST", `/api/work-orders/${w.id}/costs`, { kind: "Parts", description: "Suku cadang", amount: between(300, 4500) * 1000 }, { soft: true });
      await api("POST", `/api/work-orders/${w.id}/costs`, { kind: "Labor", description: "Jasa teknisi", amount: between(150, 900) * 1000, hours: between(1, 6) }, { soft: true });
      await api("POST", `/api/work-orders/${w.id}/complete`, { resolution: "Selesai, unit berfungsi normal." }, { soft: true });
    }
  }
  for (const m of machines.slice(0, 3)) await api("POST", "/api/maintenance-schedules", { assetId: m.id, title: "Servis berkala tiap 90 hari", everyDays: 90, leadDays: 7, firstDueDate: iso(addDays(today, between(15, 60))), priority: "Medium", assignedTo: myId, checklist: ["Periksa oli", "Bersihkan filter", "Catat jam kerja"] }, { soft: true });

  // ───────── stocktake ─────────
  log("\n[6/9] Stocktakes: one closed (with differences settled), one spot check in progress, one schedule");
  const st = await api("POST", "/api/stocktakes", { name: "Opname Kantor Pusat — kuartal lalu", locationId: loc.hq }, { soft: true });
  if (st) {
    const items = (await api("GET", `/api/stocktakes/${st.id}/items?pageSize=100`)).data;
    for (const [i, it] of items.entries()) {
      if (i % 12 === 7) continue; // tidak ditemukan -> hilang
      const body = { tag: it.tag, result: i % 17 === 3 ? "Damaged" : "Found", note: i % 17 === 3 ? "Layar retak" : null, locationId: i % 11 === 5 ? loc.gudang : undefined }; // no place given = found where the register expects it (giving the head-office root made nearly every asset "found elsewhere")
      await api("POST", `/api/stocktakes/${st.id}/count`, body, { soft: true });
    }
    await api("POST", `/api/stocktakes/${st.id}/finish-counting`, undefined, { soft: true });
    const diff = (await api("GET", `/api/stocktakes/${st.id}/items?filter=unresolved&pageSize=100`)).data;
    for (const it of diff) {
      const resolution = it.result === "FoundElsewhere" ? "Corrected" : it.result === "Damaged" ? "Maintenance" : "Explained";
      // an asset that is with someone can't go to maintenance until it is checked in: explain it instead
      const done = await api("POST", `/api/stocktakes/${st.id}/items/${it.id}/resolve`, { resolution, note: "Diselesaikan saat demo" }, { soft: true, quiet: resolution !== "Explained" });
      if (done === undefined && resolution !== "Explained") await api("POST", `/api/stocktakes/${st.id}/items/${it.id}/resolve`, { resolution: "Explained", note: "Sudah diperiksa, ditindaklanjuti terpisah" }, { soft: true });
    }
    await api("POST", `/api/stocktakes/${st.id}/close`, undefined, { soft: true });
  }
  const spot = await api("POST", "/api/stocktakes", { name: "Pemeriksaan acak Gudang & Pabrik", samplePercent: 40, locationId: null }, { soft: true });
  if (spot) { const sample = (await api("GET", `/api/stocktakes/${spot.id}/items?pageSize=100`)).data; for (const it of sample.slice(0, Math.ceil(sample.length / 2))) await api("POST", `/api/stocktakes/${spot.id}/count`, { tag: it.tag, result: "Found" }, { soft: true }); }
  await api("POST", "/api/stocktake-schedules", { name: "Opname triwulanan", everyMonths: 3, samplePercent: null, firstDueDate: iso(addDays(today, 45)) }, { soft: true });

  // ───────── disposals / requests ─────────
  log("\n[7/9] A disposal waiting for a second approver");
  const old = made.find((m) => m.c === "Furnitur");
  if (old) { const cur = await api("GET", `/api/assets/${old.id}`); const ok = await api("POST", `/api/assets/${old.id}/status`, { to: "PendingDisposal", reason: "Rusak berat, tidak ekonomis diperbaiki", version: cur.version }, { soft: true }); if (ok !== undefined) await api("POST", `/api/assets/${old.id}/disposal`, { kind: "Scrapped", date: iso(today), proceeds: 0, note: "Dijual kiloan" }, { soft: true }); }

  // ───────── integrations ─────────
  log("\n[8/9] A sample read-only API key (revoked, so the list shows the idea without a live key)");
  const key = await api("POST", "/api/api-keys", { name: "Dasbor BI (contoh)", scopes: ["assets:read"], expiresInDays: 90 }, { soft: true });
  if (key?.key?.id) await api("POST", `/api/api-keys/${key.key.id}/revoke`, undefined, { soft: true });

  log("\n[9/9] Done. Summary");
  const sum = await api("GET", "/api/assets/summary", undefined, { soft: true }); if (sum) log(`   ${sum.total} active assets`);
  log("\nNext: open the Dashboard. Optional: run scripts/demo-backdate.sql on the database so the monthly charts spread over the year.");
}
main().catch((e) => { console.error("\nFAILED:", e.message); process.exit(1); });
