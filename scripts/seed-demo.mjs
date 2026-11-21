#!/usr/bin/env node
/**
 * Fills an Annaba Asset organisation with realistic DEMO data through the normal API, so every screen, chart, report and hand-over between roles
 * has something to show: register, custody with confirmations, requests and damage/loss reports, stocktakes, maintenance, depreciation incl. closed
 * months and a correction, fiscal groups, disposals (approved, rejected, waiting), access requests and reviews, invitations, account closure,
 * suspended/deactivated/locked people, integrations, attachments and RFID codes.
 *
 *   1) demo accounts (once):  DEMO_USERS_PASSWORD='…' dotnet AnnabaAsset.Api.dll --seed-demo-users      (see api/src/AnnabaAsset.Api/DemoUsers.cs)
 *   2) this script:           DEMO_BASE_URL=https://… DEMO_EMAIL=admin@… DEMO_PASSWORD='…' DEMO_USERS_PASSWORD='…' node scripts/seed-demo.mjs
 *
 * - DEMO_EMAIL is a Super Admin of the organisation being filled. It must not have two-step verification on while this runs (the script cannot type
 *   an authenticator code); switch it on again afterwards.
 * - DEMO_USERS_PASSWORD / DEMO_EMAIL_DOMAIN must match what step 1 used. Without the demo accounts the script still fills the register, finance,
 *   maintenance and stocktakes, but the flows between people (requests, approvals, confirmations, access) stay empty.
 * - Nothing is deleted. It refuses to run twice (it looks for its own first category) unless DEMO_FORCE=1.
 * - Assets cannot be deleted in Annaba Asset (only archived), so run this in a demo organisation, or before real data goes in.
 * - Passwords are only sent to the sign-in and re-confirm endpoints.
 * - Optional afterwards: scripts/demo-backdate.sql spreads the creation dates over the last 12 months so the "per month" charts have a shape.
 */
const BASE = (process.env.DEMO_BASE_URL ?? "http://localhost:3000").replace(/\/$/, "");
const EMAIL = process.env.DEMO_EMAIL; const PASSWORD = process.env.DEMO_PASSWORD;
const PEOPLE_PASSWORD = process.env.DEMO_USERS_PASSWORD ?? "";
const DOMAIN = (process.env.DEMO_EMAIL_DOMAIN ?? "demo.annabadigital.io").replace(/^@/, "").toLowerCase();
if (!EMAIL || !PASSWORD) { console.error("Set DEMO_EMAIL and DEMO_PASSWORD (and DEMO_BASE_URL, DEMO_USERS_PASSWORD)."); process.exit(2); }

const origin = new URL(BASE).origin;
const log = (...a) => console.log(...a);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// ───────── one signed-in person = one cookie jar ─────────
function session(email, password) {
  const s = { email, password, cookie: "", csrf: "", id: null, name: email };
  s.raw = async (method, path, body, { binary } = {}) => {
    const headers = { Origin: origin };
    if (binary) headers["Content-Type"] = "application/octet-stream"; else headers["Content-Type"] = "application/json";
    if (s.cookie) headers.Cookie = s.cookie;
    if (s.csrf && method !== "GET") headers["X-CSRF-Token"] = s.csrf;
    const res = await fetch(BASE + path, { method, headers, body: body === undefined ? undefined : binary ? body : JSON.stringify(body), redirect: "manual" });
    for (const c of res.headers.getSetCookie?.() ?? []) { const kv = c.split(";")[0]; const k = kv.slice(0, kv.indexOf("=")); const v = kv.slice(kv.indexOf("=") + 1); if (/sid$/i.test(k)) s.cookie = v ? `${k}=${v}` : ""; }
    const text = await res.text(); let json; try { json = text ? JSON.parse(text) : undefined; } catch { json = undefined; }
    return { status: res.status, json, text, retryAfter: Number(res.headers.get("retry-after") ?? 0) };
  };
  s.api = async (method, path, body, { soft = false, quiet = false, binary = false } = {}) => {
    let r = await s.raw(method, path, body, { binary });
    if (r.status === 403 && r.json?.error?.code === "reauth_required") { const a = await s.raw("POST", "/api/auth/reauth", { password: s.password }); if (a.status >= 300) throw new Error(`Re-confirming the password of ${s.email} failed (${a.status}).`); r = await s.raw(method, path, body, { binary }); }
    if (r.status === 403 && /csrf/i.test(r.json?.error?.message ?? "")) { s.csrf = (await s.raw("GET", "/api/auth/csrf")).json.token; r = await s.raw(method, path, body, { binary }); }
    if (r.status >= 300) {
      const msg = `[${s.name}] ${method} ${path} → ${r.status} ${r.json?.error?.message ?? r.text.slice(0, 160)} ${JSON.stringify(r.json?.error?.fields ?? "")}`;
      if (soft) { if (!quiet) log("   (skipped) " + msg); return undefined; } throw new Error(msg);
    }
    return r.json ?? {}; // an empty answer (204) still means it worked
  };
  s.login = async () => {
    s.csrf = (await s.raw("GET", "/api/auth/csrf")).json?.token ?? "";
    for (let attempt = 0; ; attempt++) {
      const r = await s.raw("POST", "/api/auth/login", { email: s.email, password: s.password });
      if (r.status === 429 && attempt < 3) { const wait = Math.min(Math.max(r.retryAfter || 60, 10), 310); log(`   (sign-in limit reached, waiting ${wait}s…)`); await sleep(wait * 1000); continue; }
      if (r.status >= 300) throw new Error(`Sign-in as ${s.email} failed: ${r.json?.error?.message ?? r.status}`);
      if (r.json?.mfaRequired || r.json?.requiresMfa || r.json?.state === "mfa_required") throw new Error(`${s.email} has two-step verification on. Switch it off for the run, then try again.`);
      break;
    }
    s.csrf = (await s.raw("GET", "/api/auth/csrf")).json?.token ?? s.csrf;
    const me = await s.api("GET", "/api/auth/me"); s.id = me.user?.id ?? me.id; s.name = me.user?.name ?? me.name ?? s.email;
    return s;
  };
  return s;
}

// small deterministic random so a re-run looks the same
let seed = 20261109; const rnd = () => (seed = (seed * 1664525 + 1013904223) % 4294967296) / 4294967296;
const pick = (a) => a[Math.floor(rnd() * a.length)]; const between = (a, b) => Math.round(a + rnd() * (b - a));
const today = new Date(); const iso = (d) => d.toISOString().slice(0, 10);
const addDays = (d, n) => new Date(d.getTime() + n * 86400000); const monthsAgo = (n, day = 5) => new Date(Date.UTC(today.getUTCFullYear(), today.getUTCMonth() - n, day));

// a tiny but valid one-page PDF (invoice / warranty card) for the Files tab
function pdf(lines) {
  const esc = (t) => t.replace(/[\\()]/g, (m) => "\\" + m);
  const content = ["BT", "/F1 16 Tf", "60 780 Td", ...lines.flatMap((l, i) => [i === 0 ? `(${esc(l)}) Tj` : `0 -24 Td (${esc(l)}) Tj`]), "ET"].join("\n");
  const objs = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
    `<< /Length ${Buffer.byteLength(content)} >>\nstream\n${content}\nendstream`, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"];
  let out = "%PDF-1.4\n"; const offs = [];
  objs.forEach((o, i) => { offs.push(Buffer.byteLength(out)); out += `${i + 1} 0 obj\n${o}\nendobj\n`; });
  const xref = Buffer.byteLength(out);
  out += `xref\n0 ${objs.length + 1}\n0000000000 65535 f \n${offs.map((o) => String(o).padStart(10, "0") + " 00000 n \n").join("")}trailer\n<< /Size ${objs.length + 1} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`;
  return Buffer.from(out, "latin1");
}
const rupiah = (n) => "Rp " + Math.round(n).toLocaleString("id-ID");

async function main() {
  log(`Signing in to ${BASE} as ${EMAIL}…`);
  const admin = await session(EMAIL, PASSWORD).login();
  const api = admin.api; const myId = admin.id;
  log("Signed in as", admin.name);

  const existing = await api("GET", "/api/asset-categories");
  if (existing.some((c) => c.name === "Laptop & Komputer") && process.env.DEMO_FORCE !== "1") throw new Error("Demo data seems to be here already (category 'Laptop & Komputer' exists). Set DEMO_FORCE=1 to add again.");

  // ───────── the demo people (created by --seed-demo-users) ─────────
  const P = {}; // key → { id, name, email, s (session, signed in on first use) }
  const keys = ["andi.saputra", "siti.rahmawati", "bambang.hidayat", "dewi.anggraini", "hendra.kurniawan", "ratna.wulandari", "agus.setiawan", "putri.maharani", "fajar.ramadhan", "nina.oktaviani", "rudi.hermawan", "intan.permatasari", "yoga.prasetyo", "lukman.hakim", "dimas.saputro"];
  const found = (await api("GET", `/api/users?q=${encodeURIComponent("@" + DOMAIN)}&pageSize=100`, undefined, { soft: true }))?.data ?? [];
  for (const k of keys) { const u = found.find((x) => x.email === `${k}@${DOMAIN}`); if (u) P[k] = { id: u.id, name: u.name, email: u.email }; }
  const havePeople = Object.keys(P).length >= 10 && PEOPLE_PASSWORD.length > 0;
  if (!havePeople) log(`\n!! Demo accounts @${DOMAIN} not found (or DEMO_USERS_PASSWORD not set). Only the admin's data will be made; run --seed-demo-users first for the flows between people.`);
  else log(`Found ${Object.keys(P).length} demo accounts @${DOMAIN}`);
  const as = async (k) => { const p = P[k]; if (!p) return undefined; if (!p.s) { p.s = await session(p.email, PEOPLE_PASSWORD).login(); } return p.s; };
  const who = (k) => P[k]?.id;

  // ───────── master data ─────────
  log("\n[1/14] Categories, locations, cost centers, vendors, models");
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
  loc.sby = (await api("POST", "/api/locations", { code: "SBY", name: "Kantor Cabang Surabaya", type: "Gedung" })).id;
  const cc = {};
  for (const [code, name] of [["OPS", "Operasional"], ["IT", "Teknologi Informasi"], ["PRD", "Produksi"], ["LOG", "Logistik"], ["GEN", "Umum & Pengadaan"], ["SLS", "Penjualan"]]) cc[code] = (await api("POST", "/api/cost-centers", { code, name })).id;
  const vendors = [];
  for (const [name, contact, email, phone] of [["PT Dunia Komputindo", "Rina", "sales@duniakomputindo.example", "021-5550101"], ["CV Mitra Jaringan", "Budi", "info@mitrajaringan.example", "021-5550102"], ["PT Astra Otomotif Demo", "Sari", "fleet@astra-demo.example", "021-5550103"], ["PT Teknik Presisi", "Hendra", "service@teknikpresisi.example", "021-5550104"], ["Toko Furnitur Jaya", "Lina", "order@furniturjaya.example", "021-5550105"]])
    vendors.push((await api("POST", "/api/vendors", { name, contactName: contact, email, phone, notes: "Vendor contoh untuk demo" })).id);
  const models = {};
  for (const [c, brand, name] of [["Laptop & Komputer", "Lenovo", "ThinkPad T14"], ["Laptop & Komputer", "Dell", "Latitude 5440"], ["Laptop & Komputer", "Apple", "MacBook Air M2"], ["Perangkat Jaringan", "Cisco", "Catalyst 9200"], ["Perangkat Jaringan", "Ubiquiti", "UniFi U6 Pro"],
    ["Kendaraan", "Toyota", "Avanza"], ["Kendaraan", "Mitsubishi", "L300"], ["Mesin Produksi", "Haas", "VF-2 CNC"], ["Mesin Produksi", "Atlas Copco", "GA 37 Compressor"], ["Peralatan Kantor", "Epson", "EcoTank L6290"], ["Peralatan Kantor", "Epson", "EB-X51 Projector"]])
    models[name] = (await api("POST", "/api/asset-models", { categoryId: cat[c], brand, name })).id;
  // one archived record of each kind so "show archived" has something
  const oldVendor = (await api("POST", "/api/vendors", { name: "CV Lama Sentosa (tidak aktif)", contactName: "—", email: "lama@sentosa.example" })).id;
  await api("POST", `/api/vendors/${oldVendor}/archive`, undefined, { soft: true });

  // ───────── assets ─────────
  log("\n[2/14] Assets (about 85, with costs, warranties, serial numbers, parts)");
  const made = []; // {id, tag, c, cost, acquired, name}
  async function asset(name, c, cost, acquired, extra = {}) {
    const a = await api("POST", "/api/assets", {
      name, categoryId: cat[c], status: "InStock", acquisitionCost: cost, currency: "IDR", acquisitionDate: iso(acquired), warrantyUntil: extra.warranty ?? iso(addDays(acquired, 365 * between(1, 3))),
      serialNo: extra.serial ?? `${c.slice(0, 2).toUpperCase()}${between(100000, 999999)}`, locationId: extra.loc, costCenterId: extra.cc, vendorId: extra.vendor, modelId: extra.model, parentAssetId: extra.parent, customFields: extra.fields ?? {},
    });
    const row = { id: a.id, tag: a.tag, c, cost, acquired, name }; made.push(row); return row;
  }
  const laptops = [];
  for (let i = 0; i < 28; i++) { const m = pick(["Lenovo ThinkPad T14", "Dell Latitude 5440", "MacBook Air M2"]); const mm = m.startsWith("Len") ? "ThinkPad T14" : m.startsWith("Dell") ? "Latitude 5440" : "MacBook Air M2";
    // a few warranties end within the next weeks, so the dashboard has something "needing attention"
    const warranty = i % 9 === 4 ? iso(addDays(today, between(6, 28))) : undefined;
    laptops.push(await asset(`${m} #${i + 1}`, "Laptop & Komputer", between(11, 26) * 1_000_000, monthsAgo(between(1, 40)), { loc: pick([loc["HQ-L1"], loc["HQ-L2"]]), cc: cc.IT, vendor: vendors[0], model: models[mm], warranty, fields: { ram_gb: pick([8, 16, 32]), processor: m.startsWith("Mac") ? "Apple M2" : pick(["Core i5", "Core i7"]) } })); }
  const network = [];
  for (let i = 0; i < 8; i++) network.push(await asset(`${i % 2 ? "Switch Catalyst 9200" : "Access Point UniFi U6 Pro"} #${i + 1}`, "Perangkat Jaringan", between(4, 38) * 1_000_000, monthsAgo(between(3, 36)), { loc: i % 2 ? loc["HQ-SR"] : loc["HQ-L2"], cc: cc.IT, vendor: vendors[1], model: models[i % 2 ? "Catalyst 9200" : "UniFi U6 Pro"], fields: { ip: `10.10.${i}.${between(2, 250)}` } }));
  const vehicles = [];
  for (let i = 0; i < 6; i++) vehicles.push(await asset(i < 4 ? `Toyota Avanza B ${1000 + i * 37} DEM` : `Mitsubishi L300 B ${9000 + i} DEM`, "Kendaraan", i < 4 ? between(210, 260) * 1_000_000 : between(270, 320) * 1_000_000, monthsAgo(between(6, 44)), { loc: loc.gudang, cc: cc.LOG, vendor: vendors[2], model: models[i < 4 ? "Avanza" : "L300"], fields: { plat: `B ${1000 + i * 37} DEM`, bbm: i < 4 ? "Bensin" : "Solar" } }));
  const machines = [];
  for (const [n, m, cost, where] of [["Mesin CNC Haas VF-2 — Lini A", "VF-2 CNC", 1_850_000_000, loc["PBK-A"]], ["Mesin CNC Haas VF-2 — Lini B", "VF-2 CNC", 1_790_000_000, loc["PBK-B"]], ["Kompresor Atlas Copco GA 37", "GA 37 Compressor", 420_000_000, loc["PBK-A"]], ["Kompresor Atlas Copco GA 37 (cadangan)", "GA 37 Compressor", 395_000_000, loc["PBK-B"]]])
    machines.push(await asset(n, "Mesin Produksi", cost, monthsAgo(between(10, 42)), { loc: where, cc: cc.PRD, vendor: vendors[3], model: models[m], fields: { kapasitas: between(40, 120) } }));
  // komponen: spindle dan panel kontrol sebagai bagian dari mesin CNC
  await asset("Spindle Motor 12k RPM (Lini A)", "Mesin Produksi", 145_000_000, monthsAgo(14), { loc: loc["PBK-A"], cc: cc.PRD, vendor: vendors[3], parent: machines[0].id });
  await asset("Panel Kontrol Haas NGC (Lini A)", "Mesin Produksi", 88_000_000, monthsAgo(14), { loc: loc["PBK-A"], cc: cc.PRD, vendor: vendors[3], parent: machines[0].id });
  const furniture = [];
  for (let i = 0; i < 20; i++) furniture.push(await asset(pick(["Meja kerja", "Kursi ergonomis", "Lemari arsip", "Meja rapat"]) + ` #${i + 1}`, "Furnitur", between(1, 9) * 1_000_000, monthsAgo(between(2, 46)), { loc: pick([loc["HQ-L1"], loc["HQ-L2"], loc.gudang]), cc: cc.GEN, vendor: vendors[4] }));
  const office = [];
  for (let i = 0; i < 10; i++) { const kind = ["Printer multifungsi", "Proyektor", "Mesin hitung uang", "Dispenser"][i % 4];
    office.push(await asset(`${kind} #${i + 1}`, "Peralatan Kantor", between(2, 18) * 1_000_000, monthsAgo(between(1, 30)), { loc: pick([loc["HQ-L1"], loc["HQ-L2"]]), cc: cc.GEN, vendor: vendors[0], model: kind === "Printer multifungsi" ? models["EcoTank L6290"] : kind === "Proyektor" ? models["EB-X51 Projector"] : undefined })); }
  for (let i = 0; i < 4; i++) await asset(`Laptop Cabang Surabaya #${i + 1}`, "Laptop & Komputer", between(12, 18) * 1_000_000, monthsAgo(between(2, 20)), { loc: loc.sby, cc: cc.SLS, vendor: vendors[0], model: models["ThinkPad T14"], fields: { ram_gb: 16, processor: "Core i5" } });
  await asset("Gedung Kantor Pusat (renovasi lantai 2)", "Bangunan", 3_400_000_000, monthsAgo(30), { loc: loc.hq, cc: cc.GEN });
  // one archived asset (registered by mistake) for the "archived" filter
  const dup = await asset("Kursi ergonomis (input ganda)", "Furnitur", 2_500_000, monthsAgo(1), { loc: loc.gudang, cc: cc.GEN, vendor: vendors[4] });
  { const cur = await api("GET", `/api/assets/${dup.id}`); await api("POST", `/api/assets/${dup.id}/archive`, { reason: "Tercatat dua kali", version: cur.version }, { soft: true }); }
  log(`   ${made.length} assets`);

  // ───────── custody ─────────
  log("\n[3/14] Custody: hand-outs to people, confirmations, a transfer, returns");
  const issued = []; // { asset, holderKey, assignmentId? }
  async function handOut(a, holderId, note, opts = {}) {
    const cur = await api("GET", `/api/assets/${a.id}`);
    const r = await api("POST", `/api/assets/${a.id}/check-out`, { holderUserId: holderId, condition: opts.condition ?? pick(["Good", "Good", "Fair"]), note, dueDate: opts.due ?? null, version: cur.version }, { soft: true });
    return r !== undefined;
  }
  if (havePeople) {
    const plan = [ // who holds what (laptops by index), so "Dipegang oleh" and "Aset Saya" look like a real office
      ["andi.saputra", laptops[0]], ["siti.rahmawati", laptops[1]], ["bambang.hidayat", laptops[2]], ["dewi.anggraini", laptops[3]], ["hendra.kurniawan", laptops[4]],
      ["ratna.wulandari", laptops[5]], ["agus.setiawan", laptops[6]], ["putri.maharani", laptops[7]], ["putri.maharani", laptops[8]], ["fajar.ramadhan", laptops[9]],
      ["nina.oktaviani", laptops[10]], ["rudi.hermawan", laptops[11]], ["intan.permatasari", laptops[12]], ["yoga.prasetyo", laptops[13]], ["lukman.hakim", laptops[14]],
      ["nina.oktaviani", vehicles[4]], ["rudi.hermawan", vehicles[0]], ["lukman.hakim", vehicles[1]], ["agus.setiawan", office[1]], ["nina.oktaviani", office[0]],
      ["fajar.ramadhan", office[4]], ["intan.permatasari", office[2]], ["dimas.saputro", laptops[15]],
    ];
    for (const [k, a] of plan) if (await handOut(a, who(k), a.c === "Kendaraan" ? "Kendaraan operasional" : "Untuk pekerjaan harian", { due: a === laptops[7] ? iso(addDays(today, 2)) : a === vehicles[0] ? iso(addDays(today, 21)) : null })) issued.push({ a, k });
    // the admin also holds one so "Aset Saya" is not empty for the presenter
    if (await handOut(laptops[16], myId, "Laptop presentasi")) issued.push({ a: laptops[16], k: null });
    // most people confirm receipt; Fajar and Rudi have not yet (dashboard: "receipts not confirmed")
    let confirmed = 0;
    for (const k of keys) {
      if (k === "fajar.ramadhan" || k === "rudi.hermawan" || !P[k] || !issued.some((x) => x.k === k)) continue;
      const s = await as(k); const mine = await s.api("GET", "/api/me/assets", undefined, { soft: true }) ?? [];
      for (const m of mine) if (m.assignmentId && !m.acknowledgedAt && (await s.api("POST", `/api/assignments/${m.assignmentId}/acknowledge`, undefined, { soft: true })) !== undefined) confirmed++;
    }
    { const mine = await api("GET", "/api/me/assets", undefined, { soft: true }) ?? []; for (const m of mine) if (m.assignmentId) await api("POST", `/api/assignments/${m.assignmentId}/acknowledge`, undefined, { soft: true }); }
    // …and a projector, due back in 5 days and not confirmed yet: press "Confirm receipt" in My Assets during the demo
    if (await handOut(office[5], myId, "Dipinjam untuk presentasi ke calon klien", { due: iso(addDays(today, 5)), condition: "Good" })) issued.push({ a: office[5], k: null });
    // a transfer: a projector moves from Agus to Intan; Putri's second laptop goes back to stock
    { const cur = await api("GET", `/api/assets/${office[1].id}`); await api("POST", `/api/assets/${office[1].id}/transfer`, { toUserId: who("intan.permatasari"), condition: "Good", note: "Dipakai tim Keuangan untuk presentasi bulanan", version: cur.version }, { soft: true }); }
    { const cur = await api("GET", `/api/assets/${laptops[8].id}`); await api("POST", `/api/assets/${laptops[8].id}/check-in`, { condition: "Good", note: "Laptop cadangan dikembalikan", version: cur.version }, { soft: true }); }
    // Dimas leaves the company: laptop returned before his account is deactivated (step 11)
    { const cur = await api("GET", `/api/assets/${laptops[15].id}`); await api("POST", `/api/assets/${laptops[15].id}/check-in`, { condition: "Fair", note: "Dikembalikan saat offboarding", version: cur.version }, { soft: true }); }
    log(`   ${issued.length} hand-outs, ${confirmed} receipts confirmed by the holders, 1 transfer, 2 returns`);
  } else {
    const holders = (await api("GET", "/api/assets/holders", undefined, { soft: true })) ?? [{ id: myId }];
    for (let i = 0; i < 5; i++) if (await handOut(laptops[i], holders[i % holders.length].id, "Untuk pekerjaan harian")) issued.push({ a: laptops[i], k: null });
    log(`   ${issued.length} hand-outs (only to the people already in this organisation)`);
  }

  // ───────── finance ─────────
  log("\n[4/14] Finance: policies, monthly run, closed months, a correction, tax groups");
  const policies = [["Laptop & Komputer", 36], ["Perangkat Jaringan", 48], ["Kendaraan", 96], ["Mesin Produksi", 120], ["Furnitur", 96], ["Peralatan Kantor", 48], ["Bangunan", 240]];
  const fiscalOf = { "Laptop & Komputer": "Group1", "Perangkat Jaringan": "Group1", "Peralatan Kantor": "Group1", Kendaraan: "Group2", Furnitur: "Group2", "Mesin Produksi": "Group2", Bangunan: "BuildingPermanent" };
  const fin = havePeople ? await as("dewi.anggraini") : admin; // the finance controller does the finance work
  await fin.api("PUT", "/api/finance/settings", { capitalizationThreshold: 2_000_000, defaultMethod: "StraightLine" }, { soft: true });
  let policed = 0;
  for (const a of made) {
    if (a === dup) continue;
    const [, life] = policies.find((p) => p[0] === a.c); if (a.cost < 2_000_000) continue;
    const start = `${iso(a.acquired).slice(0, 7)}-01`; const method = a.c === "Mesin Produksi" || a.c === "Kendaraan" ? "DecliningBalance" : "StraightLine";
    const ok = await fin.api("PUT", `/api/assets/${a.id}/finance`, { method, usefulLifeMonths: life, residualValue: Math.round(a.cost * (a.c === "Bangunan" ? 0.1 : 0.05)), start }, { soft: true });
    if (ok) { policed++; await fin.api("PUT", `/api/assets/${a.id}/finance/fiscal`, { group: fiscalOf[a.c], method: fiscalOf[a.c].startsWith("Building") ? "StraightLine" : (a.c === "Mesin Produksi" || a.c === "Kendaraan" ? "DecliningBalance" : "StraightLine") }, { soft: true }); }
  }
  log(`   ${policed} assets have a depreciation policy`);
  const run = await fin.api("POST", "/api/finance/depreciation/run", { period: `${iso(today).slice(0, 7)}-01` }, { soft: true }); log("   depreciation run:", JSON.stringify(run));
  const periods = (await fin.api("GET", "/api/finance/periods", undefined, { soft: true })) ?? [];
  const toClose = periods.filter((p) => p.status === "Open" && p.period.slice(0, 7) < iso(today).slice(0, 7)).map((p) => p.period).sort();
  let closed = 0; for (const p of toClose) { if (await fin.api("POST", `/api/finance/periods/${p}/close`, undefined, { soft: true }) !== undefined) closed++; }
  log(`   ${closed} past months closed`);
  if (toClose.length) {
    await fin.api("POST", `/api/assets/${vehicles[0].id}/finance/adjustments`, { correctsPeriod: toClose[toClose.length - 1], amount: 1_250_000, reason: "Biaya pengiriman unit baru terlambat dicatat" }, { soft: true });
    await fin.api("POST", `/api/assets/${machines[1].id}/finance/adjustments`, { correctsPeriod: toClose[toClose.length - 2] ?? toClose[toClose.length - 1], amount: -3_400_000, reason: "Koreksi nilai residu sesuai penilaian ulang" }, { soft: true });
  }

  // ───────── maintenance ─────────
  log("\n[5/14] Maintenance: work orders (open, assigned, in progress, overdue, finished, closed, cancelled), schedules, vehicle km and documents");
  const tech = havePeople ? await as("bambang.hidayat") : admin;
  const techId = havePeople ? who("bambang.hidayat") : myId;
  const wo = [];
  const titles = ["Servis berkala", "Ganti oli dan filter", "Kalibrasi spindle", "Perbaikan bunyi tidak normal", "Pengecekan rem", "Ganti ban depan", "Pembersihan filter udara", "Perbaikan kebocoran angin"];
  for (const [i, m] of [...machines, ...vehicles.slice(0, 5), office[0], network[1]].entries()) {
    const due = i === 2 || i === 6 ? iso(addDays(today, -between(3, 9))) : iso(addDays(today, between(2, 25))); // two are overdue
    const w = await api("POST", "/api/work-orders", { assetId: m.id, title: titles[i % titles.length], description: "Laporan operator: perlu pemeriksaan dan tindakan.", priority: ["Medium", "High", "Low", "Urgent"][i % 4], dueDate: due, assignedTo: i % 5 === 4 ? null : techId, checklist: ["Periksa kondisi", "Lakukan pekerjaan", "Uji hasil"] }, { soft: true });
    if (w) wo.push({ id: w.id, m, i });
  }
  for (const [k, w] of wo.entries()) {
    if (k % 5 === 4) continue;                 // unassigned, open
    if (k % 3 === 2) continue;                 // assigned, not started
    await tech.api("POST", `/api/work-orders/${w.id}/start`, undefined, { soft: true });
    if (k % 3 === 0) {
      await tech.api("PUT", `/api/work-orders/${w.id}/checklist`, { steps: ["Periksa kondisi", "Lakukan pekerjaan", "Uji hasil"].map((text) => ({ text, done: true })) }, { soft: true });
      await tech.api("POST", `/api/work-orders/${w.id}/costs`, { kind: "Parts", description: pick(["Filter oli", "Bearing", "Kampas rem", "Selang udara"]), amount: between(300, 4500) * 1000 }, { soft: true });
      await tech.api("POST", `/api/work-orders/${w.id}/costs`, { kind: "Labor", description: "Jasa teknisi", amount: between(150, 900) * 1000, hours: between(1, 6) }, { soft: true });
      if (k % 2 === 0) await tech.api("POST", `/api/work-orders/${w.id}/costs`, { kind: "Vendor", description: "Jasa vendor PT Teknik Presisi", amount: between(800, 2500) * 1000 }, { soft: true });
      await tech.api("POST", `/api/work-orders/${w.id}/complete`, { resolution: "Selesai, unit berfungsi normal." }, { soft: true });
      if (k === 0) await api("POST", `/api/work-orders/${w.id}/close`, undefined, { soft: true }); // checked and closed by the manager
    } else {
      await tech.api("PUT", `/api/work-orders/${w.id}/checklist`, { steps: [{ text: "Periksa kondisi", done: true }, { text: "Lakukan pekerjaan", done: false }, { text: "Uji hasil", done: false }] }, { soft: true });
    }
  }
  { const c = await api("POST", "/api/work-orders", { assetId: furniture[3].id, title: "Perbaikan roda kursi", priority: "Low", checklist: [] }, { soft: true }); if (c) await api("POST", `/api/work-orders/${c.id}/cancel`, { reason: "Kursi diganti, tidak perlu diperbaiki" }, { soft: true }); }
  // vehicles: odometer readings and the papers GA has to keep valid (STNK, annual tax, KIR for the L300s, insurance); one tax has lapsed, a few are due soon
  for (const [i, v] of vehicles.entries()) {
    const km = between(18, 95) * 1000 + between(0, 999);
    await api("POST", `/api/assets/${v.id}/meter`, { value: km - between(1500, 4000), unit: "Km", readAt: new Date(Date.now() - 30 * 864e5).toISOString(), note: "Catatan awal dari buku servis" }, { soft: true });
    await api("POST", `/api/assets/${v.id}/meter`, { value: km }, { soft: true });
    const plate = i < 4 ? `B ${1000 + i * 37} DEM` : `B ${9000 + i} DEM`;
    const docs = [
      { kind: "Registration", number: plate, expiresOn: iso(addDays(today, 365 * (i + 1) - 40)), remindDaysBefore: 60 },
      { kind: "RoadTax", number: plate, expiresOn: iso(addDays(today, i === 1 ? -9 : i === 2 ? 12 : between(60, 330))), remindDaysBefore: 30 },
      { kind: "Insurance", number: `POL-DEMO-${String(i + 1).padStart(4, "0")}`, expiresOn: iso(addDays(today, i === 3 ? 25 : between(90, 300))), remindDaysBefore: 30, notes: "All risk (polis contoh)" },
    ];
    if (i >= 4) docs.push({ kind: "Inspection", number: `KIR-DEMO-${7000 + i}`, expiresOn: iso(addDays(today, i === 4 ? 18 : 150)), remindDaysBefore: 30 });
    for (const d of docs) await api("POST", `/api/assets/${v.id}/renewals`, d, { soft: true });
  }
  for (const [i, m] of [...machines.slice(0, 3), vehicles[0], vehicles[4]].entries())
    await api("POST", "/api/maintenance-schedules", { assetId: m.id, title: i < 3 ? "Servis berkala tiap 90 hari" : "Servis kendaraan tiap 6 bulan atau 5.000 km", everyDays: i < 3 ? 90 : 180, leadDays: 7, firstDueDate: iso(addDays(today, i === 0 ? 5 : between(15, 60))), priority: "Medium", assignedTo: techId, checklist: ["Periksa oli", "Bersihkan filter", "Catat jam kerja"],
      ...(i < 3 ? {} : { everyMeter: 5000, leadMeter: 500 }) }, { soft: true });
  await api("POST", "/api/maintenance-schedules/generate", undefined, { soft: true }); // raises the work order that is due within its lead time
  // the technician finishes that preventive job (demo-backdate.sql then dates it inside the last 90 days, so "preventive on time" has a figure)
  for (const w of ((await api("GET", "/api/work-orders?pageSize=100", undefined, { soft: true }))?.data ?? []).filter((x) => x.kind === "Preventive")) {
    await tech.api("POST", `/api/work-orders/${w.id}/start`, undefined, { soft: true });
    await tech.api("PUT", `/api/work-orders/${w.id}/checklist`, { steps: ["Periksa oli", "Bersihkan filter", "Catat jam kerja"].map((text) => ({ text, done: true })) }, { soft: true });
    await tech.api("POST", `/api/work-orders/${w.id}/costs`, { kind: "Parts", description: "Oli kompresor dan filter", amount: 1_350_000 }, { soft: true });
    await tech.api("POST", `/api/work-orders/${w.id}/complete`, { resolution: "Servis berkala selesai sesuai checklist." }, { soft: true });
  }
  log(`   ${wo.length + 1} work orders, 5 schedules (2 also by km), km readings and documents (STNK, tax, KIR, insurance) on ${vehicles.length} vehicles`);

  // ───────── consumables: ATK, APD, mess supplies ─────────
  log("\n[5b/14] Stock: ATK, APD and mess supplies (receipts with prices, hand-outs to people and departments, a move to the factory, a count correction; two items run low)");
  {
    const keeper = havePeople ? await as("siti.rahmawati") : admin; // the custodian hands stock out (and can't see prices)
    const items = [
      ["ATK-A4", "Kertas A4 70gsm", "ATK", "rim", 20, 60, 48000], ["ATK-PULPEN", "Pulpen hitam", "ATK", "pcs", 50, 300, 2500], ["ATK-MAP", "Map snelhecter", "ATK", "pcs", 30, 80, 3500],
      ["APD-HELM", "Helm safety putih", "APD", "pcs", 15, 40, 85000], ["APD-SEPATU", "Sepatu safety", "APD", "pasang", 10, 24, 375000], ["APD-SRT-TGN", "Sarung tangan kerja", "APD", "pasang", 40, 150, 12000],
      ["APD-MASKER", "Masker debu N95", "APD", "pcs", 100, 120, 9000], ["MES-SABUN", "Sabun cair mess", "Mess", "liter", 10, 30, 22000], ["MES-TISU", "Tisu gulung", "Mess", "roll", 48, 96, 4500],
    ];
    const made = {};
    for (const [code, name, group, unit, min, qty, price] of items) {
      const r = await api("POST", "/api/stock/items", { code, name, group, unit, minQty: min }, { soft: true });
      if (!r) continue;
      made[code] = r.item.id;
      await api("POST", "/api/stock/receive", { itemId: r.item.id, locationId: loc.gudang, qty, unitCost: price, reference: `SJ-DEMO-${code.slice(-4)}` }, { soft: true });
    }
    const give = (code, qty, body) => made[code] && keeper.api("POST", "/api/stock/issue", { itemId: made[code], locationId: loc.gudang, qty, ...body }, { soft: true });
    for (const k of ["fajar.ramadhan", "rudi.hermawan", "bambang.hidayat", "agus.setiawan"]) if (who(k)) { await give("APD-HELM", 1, { toUserId: who(k), note: "APD karyawan" }); await give("APD-SEPATU", 1, { toUserId: who(k), note: "APD karyawan" }); }
    await give("APD-SRT-TGN", 60, { costCenterId: cc.PRD, note: "Kebutuhan lini produksi bulan ini" });
    await give("APD-MASKER", 95, { costCenterId: cc.PRD, note: "Pekerjaan gerinda" });   // below its reorder level of 100: runs low
    await give("ATK-A4", 45, { costCenterId: cc.OPS, note: "Kebutuhan kantor" });           // 15 left of 20: runs low
    await give("ATK-PULPEN", 40, { costCenterId: cc.GEN });
    await give("MES-SABUN", 6, { costCenterId: cc.GEN, note: "Mess karyawan" });
    if (made["APD-SRT-TGN"]) await keeper.api("POST", "/api/stock/transfer", { itemId: made["APD-SRT-TGN"], fromLocationId: loc.gudang, toLocationId: loc.pabrik, qty: 30, note: "Stok cadangan di pabrik" }, { soft: true });
    if (made["MES-TISU"]) await api("POST", "/api/stock/adjust", { itemId: made["MES-TISU"], locationId: loc.gudang, countedQty: 90, reason: "Stock opname bulanan: 6 roll basah terkena bocor atap" }, { soft: true });
    log(`   ${Object.keys(made).length} stock items in 3 groups, hand-outs to people and cost centers, 2 running low`);
  }
  // ───────── fuel (BBM): a month of fills on the vehicles, a receipt on each, and today's fill logged by the driver who holds the car ─────────
  log("\n[5c/14] Fuel (BBM): fills with km per litre and receipts");
  let fills = 0;
  for (const v of vehicles) {
    const meter = (await api("GET", `/api/assets/${v.id}/meter`, undefined, { soft: true }))?.value;
    if (meter == null) continue;
    const perLitre = /L300/.test(v.name) ? 6800 : 10000; // Solar / Pertalite
    for (const [n, back] of [[0, 28], [1, 21], [2, 14], [3, 7]]) {
      const litres = between(28, 38);
      const f = await api("POST", `/api/assets/${v.id}/fuel`, { filledOn: iso(addDays(today, -back)), litres, amount: litres * perLitre, currency: "IDR", odometerKm: meter - 1400 + n * between(320, 360), station: pick(["SPBU 34.171.01 Bekasi", "SPBU 34.172.12 Cikarang", "SPBU 31.128.02 Jakarta Timur"]) }, { soft: true, quiet: true });
      if (f) { fills++; if (n === 3) await api("POST", `/api/fuel/${f.id}/receipt?name=struk-${v.tag}.pdf`, pdf(["STRUK SPBU (contoh demo)", v.tag, `${f.litres} L`]), { soft: true, binary: true }); }
    }
  }
  // Rudi holds vehicles[0]: he fills up today from My Assets, which also moves the odometer on (and can bring the 5,000 km service due)
  if (havePeople) {
    const rudi = await as("rudi.hermawan"); const meter = (await api("GET", `/api/assets/${vehicles[0].id}/meter`, undefined, { soft: true }))?.value;
    if (rudi && meter != null) {
      const f = await rudi.api("POST", `/api/assets/${vehicles[0].id}/fuel`, { filledOn: iso(today), litres: 32.5, amount: 325000, currency: "IDR", odometerKm: meter + 186, station: "SPBU 34.172.12 Cikarang", note: "Isi penuh sebelum kunjungan ke pelanggan" }, { soft: true });
      if (f) { fills++; await rudi.api("POST", `/api/fuel/${f.id}/receipt?name=struk-spbu.pdf`, pdf(["STRUK SPBU 34.172.12 (contoh demo)", "Pertalite 32,5 L", "Rp 325.000"]), { soft: true, binary: true }); }
    }
  }
  log(`   ${fills} fuel fills on ${vehicles.length} vehicles`);

  // ───────── stocktake ─────────
  log("\n[6/14] Stocktakes: one closed (differences settled), one spot check in progress, one schedule");
  const counter = havePeople ? await as("siti.rahmawati") : admin;
  const st = await api("POST", "/api/stocktakes", { name: "Opname Kantor Pusat — kuartal lalu", locationId: loc.hq }, { soft: true });
  if (st) {
    const items = (await api("GET", `/api/stocktakes/${st.id}/items?pageSize=100`)).data;
    for (const [i, it] of items.entries()) {
      if (i % 12 === 7) continue; // tidak ditemukan -> hilang
      const body = { tag: it.tag, result: i % 17 === 3 ? "Damaged" : "Found", note: i % 17 === 3 ? "Layar retak" : null, locationId: i % 11 === 5 ? loc.gudang : undefined }; // no place given = found where the register expects it
      await counter.api("POST", `/api/stocktakes/${st.id}/count`, body, { soft: true });
    }
    await api("POST", `/api/stocktakes/${st.id}/finish-counting`, undefined, { soft: true });
    const diff = (await api("GET", `/api/stocktakes/${st.id}/items?filter=unresolved&pageSize=100`)).data;
    for (const it of diff) {
      const resolution = it.result === "FoundElsewhere" ? "Corrected" : it.result === "Damaged" ? "Maintenance" : "Explained";
      // an asset that is with someone can't go to maintenance until it is checked in: explain it instead
      const done = await api("POST", `/api/stocktakes/${st.id}/items/${it.id}/resolve`, { resolution, note: "Diselesaikan setelah opname" }, { soft: true, quiet: resolution !== "Explained" });
      if (done === undefined && resolution !== "Explained") await api("POST", `/api/stocktakes/${st.id}/items/${it.id}/resolve`, { resolution: "Explained", note: "Sudah diperiksa, ditindaklanjuti terpisah" }, { soft: true });
    }
    await api("POST", `/api/stocktakes/${st.id}/close`, undefined, { soft: true });
  }
  const spot = await api("POST", "/api/stocktakes", { name: "Pemeriksaan acak Gudang & Pabrik", samplePercent: 40, locationId: null }, { soft: true });
  if (spot) { const sample = (await api("GET", `/api/stocktakes/${spot.id}/items?pageSize=100`)).data; for (const it of sample.slice(0, Math.ceil(sample.length / 2))) await counter.api("POST", `/api/stocktakes/${spot.id}/count`, { tag: it.tag, result: "Found" }, { soft: true }); }
  await api("POST", "/api/stocktake-schedules", { name: "Opname triwulanan", everyMonths: 3, samplePercent: null, firstDueDate: iso(addDays(today, 45)) }, { soft: true });
  await api("POST", "/api/stocktake-schedules", { name: "Pemeriksaan acak bulanan Pabrik", locationId: loc.pabrik, everyMonths: 1, samplePercent: 25, firstDueDate: iso(addDays(today, 12)) }, { soft: true });

  // ───────── disposals ─────────
  log("\n[7/14] Disposals: one approved (sold), one rejected, one waiting for the second approver");
  const mgr = havePeople ? await as("andi.saputra") : admin;
  async function requestDisposal(a, kind, proceeds, note, reason) {
    const cur = await api("GET", `/api/assets/${a.id}`);
    if ((await mgr.api("POST", `/api/assets/${a.id}/status`, { to: "PendingDisposal", reason, version: cur.version }, { soft: true })) === undefined) return undefined;
    return mgr.api("POST", `/api/assets/${a.id}/disposal`, { kind, date: iso(today), proceeds, note }, { soft: true });
  }
  const dSold = await requestDisposal(office[8], "Sold", 750_000, "Dijual ke karyawan", "Sudah diganti unit baru");
  const dReject = await requestDisposal(furniture[5], "Scrapped", 0, "Dibuang", "Kaki meja goyang");
  await requestDisposal(furniture[0], "Scrapped", 0, "Dijual kiloan", "Rusak berat, tidak ekonomis diperbaiki");
  await requestDisposal(network[6], "Donated", 0, "Didonasikan ke sekolah binaan", "Sudah diganti perangkat baru");
  if (havePeople) {
    const rows = (await fin.api("GET", "/api/disposals?status=requested&pageSize=50", undefined, { soft: true }))?.data ?? [];
    const idOf = (a) => rows.find((r) => r.assetId === a.id)?.id;
    if (dSold && idOf(office[8])) await fin.api("POST", `/api/disposals/${idOf(office[8])}/approve`, { note: "Harga jual sesuai penawaran tertinggi" }, { soft: true });
    if (dReject && idOf(furniture[5])) await fin.api("POST", `/api/disposals/${idOf(furniture[5])}/reject`, { note: "Masih bisa diperbaiki, buat perintah kerja" }, { soft: true });
  }

  if (!havePeople) { await integrations(api); return summary(api); }

  // ───────── asset requests and reports ─────────
  log("\n[8/14] Asset requests and damage/loss reports (waiting, approved, fulfilled, rejected, cancelled)");
  const cust = await as("siti.rahmawati");
  const req = async (k, body) => (await as(k)).api("POST", "/api/asset-requests", body, { soft: true });
  await req("fajar.ramadhan", { kind: "NewAsset", categoryId: cat["Laptop & Komputer"], reason: "Laptop sekarang sering mati sendiri saat dipakai di lini produksi", neededBy: iso(addDays(today, 10)) });
  await req("rudi.hermawan", { kind: "NewAsset", categoryId: cat.Kendaraan, reason: "Kunjungan klien di Bekasi dan Karawang bertambah, butuh kendaraan operasional", neededBy: iso(addDays(today, 20)) });
  await req("putri.maharani", { kind: "NewAsset", categoryId: cat["Perangkat Jaringan"], reason: "Sinyal WiFi lantai 2 lemah di ruang rapat" });
  const rIntan = await req("intan.permatasari", { kind: "NewAsset", categoryId: cat["Peralatan Kantor"], reason: "Printer bersama di keuangan untuk cetak faktur", neededBy: iso(addDays(today, 7)) });
  const rAgus = await req("agus.setiawan", { kind: "NewAsset", categoryId: cat["Laptop & Komputer"], reason: "Laptop untuk staf operasional baru", neededBy: iso(addDays(today, 3)) });
  const rYoga = await req("yoga.prasetyo", { kind: "NewAsset", categoryId: cat.Furnitur, reason: "Kursi ergonomis karena sakit punggung" });
  const rPutri = await req("putri.maharani", { kind: "NewAsset", categoryId: cat["Peralatan Kantor"], reason: "Proyektor untuk pelatihan internal" });
  await req("fajar.ramadhan", { kind: "ReportDamaged", assetId: laptops[9].id, reason: "Engsel layar patah setelah terjatuh dari meja" });
  await req("rudi.hermawan", { kind: "ReportLost", assetId: laptops[11].id, reason: "Tas berisi laptop hilang di kereta, sudah lapor polisi" });
  const rNina = await req("nina.oktaviani", { kind: "ReportDamaged", assetId: office[0].id, reason: "Printer menarik dua kertas sekaligus dan macet" });
  if (rIntan) await mgr.api("POST", `/api/asset-requests/${rIntan.id}/approve`, { note: "Disetujui, menunggu unit dari gudang" }, { soft: true });
  if (rAgus) { await mgr.api("POST", `/api/asset-requests/${rAgus.id}/approve`, { note: "Disetujui" }, { soft: true }); await cust.api("POST", `/api/asset-requests/${rAgus.id}/fulfil`, { assetId: laptops[20].id, note: "Diserahkan dari stok" }, { soft: true }); }
  if (rYoga) await mgr.api("POST", `/api/asset-requests/${rYoga.id}/reject`, { note: "Pakai kursi ergonomis cadangan di Gudang Bekasi" }, { soft: true });
  if (rPutri) await (await as("putri.maharani")).api("POST", `/api/asset-requests/${rPutri.id}/cancel`, undefined, { soft: true });
  if (rNina) await cust.api("POST", `/api/asset-requests/${rNina.id}/approve`, { note: "Ditarik untuk diperbaiki" }, { soft: true });
  // the presenter's own request, so "My requests" is not empty
  await api("POST", "/api/asset-requests", { kind: "NewAsset", categoryId: cat["Peralatan Kantor"], reason: "Pointer presentasi nirkabel untuk ruang rapat", neededBy: iso(addDays(today, 14)) }, { soft: true });
  // the approver cannot approve their own request: Andi asks, and only someone else may decide (left waiting for the demo)
  await mgr.api("POST", "/api/asset-requests", { kind: "NewAsset", categoryId: cat["Laptop & Komputer"], reason: "Laptop kedua untuk presentasi ke klien" }, { soft: true });

  // ───────── roles and access ─────────
  log("\n[9/14] A custom role, access requests (waiting, approved, rejected) and an access review in progress");
  const want = ["assets.read", "assets.view_cost", "asset_master.read", "stocktake.read", "maintenance.read", "finance.read", "asset_reports.read", "asset_reports.export", "audit.read"];
  await api("POST", "/api/roles", { name: "Auditor Eksternal (baca saja)", description: "Akses baca untuk auditor KAP selama audit tahunan", permissions: want }, { soft: true });
  const roles = (await api("GET", "/api/roles", undefined, { soft: true })) ?? [];
  const roleId = (key) => (Array.isArray(roles) ? roles : roles.data ?? []).find((r) => r.key === key)?.id;
  const ask = async (k, roleKey, reason) => roleId(roleKey) ? (await as(k)).api("POST", "/api/access-requests", { roleId: roleId(roleKey), reason }, { soft: true }) : undefined;
  await ask("putri.maharani", "asset_custodian", "Membantu pencatatan aset IT dan pelabelan QR");
  await ask("intan.permatasari", "finance_controller", "Menggantikan Bu Dewi selama cuti melahirkan");
  const arAgus = await ask("agus.setiawan", "asset_custodian", "Penanggung jawab serah-terima aset di area operasional");
  const arRudi = await ask("rudi.hermawan", "asset_manager", "Ingin bisa menyetujui permintaan tim sales");
  const iam = await as("hendra.kurniawan");
  if (arAgus) await ((await iam.api("POST", `/api/access-requests/${arAgus.id}/approve`, { note: "Disetujui atasan" }, { soft: true, quiet: true })) !== undefined ? Promise.resolve() : api("POST", `/api/access-requests/${arAgus.id}/approve`, { note: "Disetujui atasan" }, { soft: true }));
  if (arRudi) await ((await iam.api("POST", `/api/access-requests/${arRudi.id}/reject`, { note: "Persetujuan permintaan cukup oleh Manajer Aset" }, { soft: true, quiet: true })) !== undefined ? Promise.resolve() : api("POST", `/api/access-requests/${arRudi.id}/reject`, { note: "Persetujuan permintaan cukup oleh Manajer Aset" }, { soft: true }));
  // Nina helped with the warehouse count as a custodian; the access review below takes that role away again
  await api("PUT", `/api/users/${who("nina.oktaviani")}/roles`, { roleIds: [roleId("user"), roleId("asset_custodian")].filter(Boolean) }, { soft: true });
  const review = await api("POST", "/api/access-reviews", { name: "Tinjauan akses triwulan IV", dueInDays: 14 }, { soft: true });
  if (review?.id) {
    const items = (await api("GET", `/api/access-reviews/${review.id}/items?pageSize=100`, undefined, { soft: true }))?.data ?? [];
    for (const [i, it] of items.entries()) {
      if (it.userId === myId) continue;
      const revoke = it.userEmail === P["nina.oktaviani"]?.email && it.role?.key === "asset_custodian";
      if (i % 3 === 2 && !revoke) continue; // still to decide during the demo
      await api("POST", `/api/access-reviews/${review.id}/items/${it.id}/decision`, { decision: revoke ? "Revoke" : "Keep", note: revoke ? "Tugas opname gudang sudah selesai" : "Masih sesuai tugas" }, { soft: true });
    }
  }
  await api("PUT", "/api/access-reviews/schedule", { enabled: true, everyDays: 90, dueInDays: 14 }, { soft: true });

  // ───────── people: invitations, closure, suspended, deactivated ─────────
  log("\n[10/14] Invitations (waiting, revoked), an account-closure request, a suspended and a deactivated account");
  await api("POST", "/api/invitations", { email: `rina.marlina@${DOMAIN}`, roleIds: [roleId("asset_custodian")].filter(Boolean), message: "Selamat bergabung di tim General Affairs" }, { soft: true });
  await iam.api("POST", "/api/invitations", { email: `teguh.santoso@${DOMAIN}`, roleIds: [roleId("user")].filter(Boolean), message: "Akun untuk staf produksi baru" }, { soft: true });
  const wrong = await iam.api("POST", "/api/invitations", { email: `wawan.salah-ketik@${DOMAIN}`, roleIds: [roleId("user")].filter(Boolean) }, { soft: true });
  if (wrong?.id) await iam.api("POST", `/api/invitations/${wrong.id}/revoke`, undefined, { soft: true });
  await (await as("yoga.prasetyo")).api("POST", "/api/me/closure", { reason: "Resign per akhir bulan, mohon akun ditutup setelah serah-terima selesai" }, { soft: true });
  await iam.api("POST", `/api/users/${who("lukman.hakim")}/suspend`, { reason: "Cuti di luar tanggungan selama 3 bulan" }, { soft: true });
  await iam.api("POST", `/api/users/${who("dimas.saputro")}/deactivate`, { reason: "Resign, aset sudah dikembalikan" }, { soft: true });

  // ───────── organisations ─────────
  log("\n[11/14] A second organisation (only when you are a platform admin)");
  const tenants = await api("GET", "/api/tenants", undefined, { soft: true, quiet: true });
  if (tenants) await api("POST", "/api/tenants", { name: "PT Maju Bersama Logistik", slug: "maju-logistik", adminEmail: `admin.logistik@${DOMAIN}` }, { soft: true });
  else log("   (skipped: this account is not a platform admin)");

  // ───────── integrations ─────────
  await integrations(api);

  // ───────── files and RFID ─────────
  log("\n[13/14] Attachments (invoice, warranty card) and RFID tag codes");
  let files = 0;
  for (const a of [machines[0], machines[1], vehicles[0], vehicles[4], laptops[0], laptops[6], network[1]]) {
    const inv = pdf(["FAKTUR PEMBELIAN (CONTOH DEMO)", `No: INV/${iso(a.acquired).replace(/-/g, "")}/${a.tag}`, `Barang: ${a.name}`, `Tanggal: ${iso(a.acquired)}`, `Nilai: ${rupiah(a.cost)}`, "Dokumen ini dibuat otomatis untuk demo."]);
    if (await api("POST", `/api/assets/${a.id}/files?name=${encodeURIComponent(`Faktur-${a.tag}.pdf`)}&description=${encodeURIComponent("Faktur pembelian")}`, inv, { soft: true, binary: true })) files++;
    const war = pdf(["KARTU GARANSI (CONTOH DEMO)", `Barang: ${a.name}`, `Nomor aset: ${a.tag}`, "Masa garansi sesuai data aset.", "Klaim melalui vendor terdaftar."]);
    if (await api("POST", `/api/assets/${a.id}/files?name=${encodeURIComponent(`Garansi-${a.tag}.pdf`)}&description=${encodeURIComponent("Kartu garansi")}`, war, { soft: true, binary: true })) files++;
  }
  let tagged = 0;
  for (const [i, a] of [...machines, ...vehicles, ...laptops.slice(0, 8)].entries()) {
    const epc = "E28011700000" + String(20260000 + i * 7919).padStart(12, "0");
    if (await api("POST", `/api/assets/${a.id}/identifiers`, { epc }, { soft: true })) tagged++;
  }
  log(`   ${files} files, ${tagged} RFID codes`);

  // ───────── security: a locked account ─────────
  log("\n[14/14] Security events: wrong passwords until Rudi's account locks for a while");
  const intruder = session(P["rudi.hermawan"].email, "salah-password-demo");
  intruder.csrf = (await intruder.raw("GET", "/api/auth/csrf")).json?.token ?? "";
  for (let i = 0; i < 5; i++) { const r = await intruder.raw("POST", "/api/auth/login", { email: intruder.email, password: "salah-password-demo" }); if (r.status === 429) break; }
  return summary(api);
}

async function integrations(api) {
  log("\n[12/14] Integrations: a read-only API key, a revoked one, and a webhook (switched off, so nothing is sent until you test it)");
  await api("POST", "/api/api-keys", { name: "Dasbor BI (baca saja)", scopes: ["assets:read"], expiresInDays: 365 }, { soft: true });
  const old = await api("POST", "/api/api-keys", { name: "Uji coba ERP (dicabut)", scopes: ["assets:read"], expiresInDays: 90 }, { soft: true });
  if (old?.key?.id) await api("POST", `/api/api-keys/${old.key.id}/revoke`, undefined, { soft: true });
  await api("POST", "/api/webhooks", { name: "Helpdesk TI (contoh)", url: "https://example.com/hooks/annaba-asset", events: ["asset.checked_out", "asset.checked_in", "asset.transferred", "asset.work_order"], active: false }, { soft: true });
}

async function summary(api) {
  log("\nDone. Summary");
  const sum = await api("GET", "/api/assets/summary", undefined, { soft: true }); if (sum) log(`   ${sum.total} active assets`);
  log("\nNext: open the Dashboard. Optional: run scripts/demo-backdate.sql on the database so the monthly charts spread over the year.");
}
main().catch((e) => { console.error("\nFAILED:", e.message); process.exit(1); });
