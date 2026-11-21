import { mkdirSync, writeFileSync } from "node:fs";
import { expect, test, type Page } from "@playwright/test";

/** Demo accounts (scripts/demo-local.sh). Local demo passwords only. */
const ADMIN_PW = process.env.TOUR_ADMIN_PASSWORD ?? "Passw0rd!demo";
const DEMO_PW = process.env.DEMO_USERS_PASSWORD ?? "Demo-Annaba-2026!";
const D = "demo.annabadigital.io";
const OUT = ".demo/tour";
mkdirSync(`${OUT}/shots`, { recursive: true });

type Check = { step: string; ok: boolean; note?: string };
const PAGES = ["/dashboard", "/my-assets", "/assets", "/stock", "/assets/renewals", "/assets/fuel", "/reports"] as const;
let shotNo = 0;

class Tour {
  checks: Check[] = []; access: Record<string, boolean> = {}; shots: string[] = [];
  constructor(public page: Page, public role: string, public slug: string) {}
  async shot(name: string) {
    await this.page.waitForLoadState("networkidle").catch(() => {});
    await this.page.waitForTimeout(600);
    const file = `${OUT}/shots/${String(++shotNo).padStart(3, "0")}-${this.slug}-${name}.png`;
    await this.page.screenshot({ path: file }); this.shots.push(file);
  }
  async step(name: string, fn: () => Promise<string | void>) {
    try { const note = await fn(); this.checks.push({ step: name, ok: true, note: note || undefined }); }
    catch (e) { this.checks.push({ step: name, ok: false, note: String((e as Error).message).split("\n")[0].slice(0, 200) }); await this.shot(`GAGAL-${name.replace(/\W+/g, "-").slice(0, 40)}`); }
  }
  save() { writeFileSync(`${OUT}/${this.slug}.json`, JSON.stringify({ role: this.role, access: this.access, checks: this.checks, shots: this.shots }, null, 2)); }
}

async function login(page: Page, email: string, pw: string) {
  await page.goto("/login");
  await page.locator('input[type="email"]').fill(email);
  await page.locator('input[type="password"]').fill(pw);
  await page.locator('input[type="password"]').press("Enter");
  await page.waitForURL((u) => !u.pathname.startsWith("/login"), { timeout: 20_000 });
}

/** Visits every screen of the new features and notes whether the role may open it. */
async function screens(t: Tour) {
  for (const p of PAGES) {
    await t.page.goto(p);
    await t.page.waitForLoadState("networkidle").catch(() => {});
    await t.page.waitForTimeout(500);
    t.access[p] = (await t.page.locator(".state-ic.lock").count()) === 0;
    await t.shot(p.replace(/\//g, "_").replace(/^_/, "") || "root");
  }
}

const btn = (page: Page, re: RegExp) => page.getByRole("button", { name: re });
const drawer = (page: Page) => page.locator('[role="dialog"]').last();
async function save(page: Page) { await drawer(page).getByRole("button", { name: /^(Save|Simpan)/ }).click(); await expect(drawer(page)).toBeHidden({ timeout: 15_000 }); }
async function pickOption(page: Page, sel: string, text: RegExp) {
  await expect.poll(() => page.locator(`${sel} option`).allTextContents().then((xs) => xs.some((x) => text.test(x))), { timeout: 15_000 }).toBe(true);
  const v = await page.locator(`${sel} option`).evaluateAll((os, src) => { const re = new RegExp(src, "i"); return (os as HTMLOptionElement[]).find((o) => re.test(o.textContent ?? ""))?.value ?? ""; }, text.source);
  if (!v) throw new Error(`No option matching ${text} in ${sel}`);
  await page.locator(sel).selectOption(v);
}
async function firstRealOption(page: Page, sel: string) {
  await expect.poll(() => page.locator(`${sel} option`).count(), { timeout: 15_000 }).toBeGreaterThan(1);
  const v = await page.locator(`${sel} option`).evaluateAll((os) => (os as HTMLOptionElement[]).map((o) => o.value).find((x) => !!x) ?? "");
  await page.locator(sel).selectOption(v);
}
async function vehicleId(page: Page, name: RegExp) {
  const r = await page.request.get("/api/assets?q=DEM&pageSize=50"); const j = await r.json();
  const a = (j.data ?? j.items ?? []).find((x: { name: string }) => name.test(x.name)); if (!a) throw new Error("vehicle not found"); return a.id as string;
}

function tour(role: string, slug: string, email: string, pw: string, body: (t: Tour) => Promise<void>) {
  test(`${role}`, async ({ page }) => {
    const t = new Tour(page, role, slug);
    await t.step("Login", async () => { await login(page, email, pw); });
    await screens(t);
    await body(t);
    t.save();
    expect(t.checks.filter((c) => !c.ok), JSON.stringify(t.checks.filter((c) => !c.ok))).toHaveLength(0);
  });
}

// ── Super Admin: new stock item, first receipt with a price ──
tour("Super Admin", "01-super-admin", "sarah.wijaya@annabadigital.io", ADMIN_PW, async (t) => {
  const { page } = t;
  await t.step("Buat barang stok baru (APD-ROMPI)", async () => {
    const have = await page.request.get("/api/stock/items?q=APD-ROMPI").then((r) => r.json()); if ((have.data ?? []).length) return "sudah ada dari run sebelumnya";
    await page.goto("/stock"); await btn(page, /^(New item|Barang baru)$/).click();
    await page.locator("#si-code").fill("APD-ROMPI");
    const group = page.locator("#si-group"); if (await group.evaluate((e) => e.tagName === "SELECT")) await pickOption(page, "#si-group", /APD/); else await group.fill("APD");
    await page.locator("#si-name").fill("Rompi reflektor"); await page.locator("#si-unit").fill("pcs"); await page.locator("#si-min").fill("10");
    await t.shot("form-barang-baru"); await save(page);
  });
  await t.step("Terima 25 rompi dengan harga (biaya rata-rata)", async () => {
    await page.goto("/stock"); await btn(page, /^(Receive|Terima)$/).first().click();
    await pickOption(page, "#sm-item", /APD-ROMPI/); await firstRealOption(page, "#sm-loc");
    await page.locator("#sm-qty").fill("25"); await page.locator("#sm-price").fill("65000"); await page.locator("#sm-ref").fill("PO-TOUR-001");
    await t.shot("form-terima-stok"); await save(page);
    await page.getByPlaceholder(/Search by code|Cari berdasarkan kode/).fill("ROMPI"); await expect(page.getByText(/25 pcs/).first()).toBeVisible();
    await t.shot("stok-rompi-25");
  });
});

// ── Custodian: hands APD to a worker, moves stock, cannot see prices ──
tour("Asset Custodian", "02-custodian", `siti.rahmawati@${D}`, DEMO_PW, async (t) => {
  const { page } = t;
  await t.step("Serahkan 1 helm safety ke Fajar", async () => {
    await page.goto("/stock"); await btn(page, /^(Hand out|Serahkan)$/).first().click();
    await pickOption(page, "#sm-item", /APD-HELM/); await firstRealOption(page, "#sm-loc"); await page.locator("#sm-qty").fill("1");
    await page.locator("#sm-who").fill("Fajar"); await drawer(page).getByRole("button", { name: /^(Choose|Pilih)$/ }).first().click();
    await page.locator("#sm-note").fill("APD karyawan baru (tur pengujian)");
    await t.shot("form-serahkan-apd"); await save(page);
  });
  await t.step("Harga tidak terlihat oleh custodian", async () => {
    await page.goto("/stock"); await btn(page, /^(Receive|Terima)$/).first().click();
    await expect(page.locator("#sm-price")).toHaveCount(0); await t.shot("form-terima-tanpa-harga"); await drawer(page).getByRole("button", { name: /^(Cancel|Batal)$/ }).click();
  });
  await t.step("Pindahkan 10 sarung tangan ke lokasi lain", async () => {
    await page.goto("/stock"); await btn(page, /^(Move|Pindahkan)$/).first().click();
    await pickOption(page, "#sm-item", /APD-SRT-TGN/); await pickOption(page, "#sm-loc", /Gudang/); await firstRealOption(page, "#sm-to"); await page.locator("#sm-qty").fill("10");
    await t.shot("form-pindah-stok"); await save(page);
  });
  await t.step("Tidak ada tombol Koreksi hitung / Barang baru", async () => {
    await page.goto("/stock"); await expect(btn(page, /^(Hand out|Serahkan)$/).first()).toBeVisible();
    const n = await btn(page, /^(New item|Barang baru)$/).count(); if (n) throw new Error("custodian sees New item"); return "Koreksi hitung: " + ((await btn(page, /^(Count correction|Koreksi hitung)$/).count()) ? "terlihat" : "tidak terlihat");
  });
});

// ── Asset Manager: km reading, renewal document, fuel fill on a vehicle, count correction ──
tour("Asset Manager", "03-asset-manager", `andi.saputra@${D}`, DEMO_PW, async (t) => {
  const { page } = t; let id = "";
  await t.step("Buka kendaraan Avanza B 1074", async () => { id = await vehicleId(page, /Avanza B 1074/); await page.goto(`/assets/${id}`); await page.getByRole("tab", { name: /Meter & (documents|dokumen)/ }).click(); await t.shot("kendaraan-meter-dokumen"); });
  await t.step("Catat km (odometer naik 120 km)", async () => {
    const cur = (await (await page.request.get(`/api/assets/${id}/meter`)).json()).value ?? 0;
    await btn(page, /^(Record reading|Catat meter)$/).click(); await page.locator("#mt-value").fill(String(Math.round(cur + 120)));
    await t.shot("form-catat-km"); await drawer(page).getByRole("button", { name: /^(Save reading|Simpan catatan)$/ }).click(); await expect(drawer(page)).toBeHidden();
    return `${cur} → ${Math.round(cur + 120)} km`;
  });
  await t.step("Tambah dokumen asuransi", async () => {
    await btn(page, /^(Add document|Tambah dokumen)$/).click(); await pickOption(page, "#rn-kind", /Insurance|Asuransi/);
    await page.locator("#rn-number").fill("POL-TOUR-2027"); const d = new Date(Date.now() + 20 * 864e5).toISOString().slice(0, 10); await page.locator("#rn-ends").fill(d);
    await t.shot("form-dokumen"); await save(page); await t.shot("kendaraan-setelah-dokumen");
  });
  await t.step("Catat pengisian BBM", async () => {
    const cur = (await (await page.request.get(`/api/assets/${id}/meter`)).json()).value ?? 0;
    await btn(page, /^(Log a fill|Catat pengisian)$/).click(); await page.locator("#fu-km").fill(String(Math.round(cur + 5))); await page.locator("#fu-l").fill("30"); await page.locator("#fu-amt").fill("300000"); await page.locator("#fu-st").fill("SPBU 34.171.01");
    await t.shot("form-bbm"); await save(page); await t.shot("kendaraan-setelah-bbm");
  });
  await t.step("Koreksi hitung tisu (stock opname)", async () => {
    await page.goto("/stock"); await expect(btn(page, /^(Receive|Terima)$/).first()).toBeVisible(); const b = btn(page, /^(Count correction|Koreksi hitung)$/).first(); if (!(await b.count())) throw new Error("Asset Manager should see Count correction (stocktake.manage)");
    await b.click(); await pickOption(page, "#sm-item", /MES-TISU/); await pickOption(page, "#sm-loc", /Gudang/); await page.locator("#sm-qty").fill("88"); await page.locator("#sm-note").fill("Hitung ulang mingguan (tur pengujian)");
    await t.shot("form-koreksi-hitung"); await save(page);
  });
  await t.step("Perpanjangan: filter jatuh tempo", async () => { await page.goto("/assets/renewals"); await t.shot("perpanjangan"); });
});

// ── Technician: sees schedules and can record a reading on an assigned vehicle ──
tour("Technician", "04-technician", `bambang.hidayat@${D}`, DEMO_PW, async (t) => {
  await t.step("Jadwal pemeliharaan (servis per km)", async () => { await t.page.goto("/maintenance/schedules"); await t.shot("jadwal-servis"); });
});

// ── Finance: sees stock value and fuel cost ──
tour("Finance Controller", "05-finance", `dewi.anggraini@${D}`, DEMO_PW, async (t) => {
  const { page } = t;
  await t.step("Nilai stok terlihat", async () => { await page.goto("/stock"); await expect(page.getByText(/Rp/).first()).toBeVisible(); await t.shot("stok-dengan-nilai"); });
  await t.step("Laporan pemakaian stok", async () => { await page.goto("/reports?key=stock-usage"); await t.shot("laporan-pemakaian-stok"); });
  await t.step("Laporan BBM per kendaraan", async () => { await page.goto("/reports?key=fuel"); await t.shot("laporan-bbm"); });
  await t.step("Laporan perpanjangan", async () => { await page.goto("/reports?key=renewals"); await t.shot("laporan-perpanjangan"); });
});

// ── User admin and auditor: what they may open, and no stock actions for the auditor ──
tour("User Admin", "06-user-admin", `hendra.kurniawan@${D}`, DEMO_PW, async () => {});
tour("Security Auditor", "07-auditor", `ratna.wulandari@${D}`, DEMO_PW, async (t) => {
  await t.step("Stok hanya-baca (tanpa tombol aksi)", async () => {
    await t.page.goto("/stock"); if (t.access["/stock"] === false) return "tidak punya akses stok"; await expect(t.page.getByRole("table").first()).toBeVisible();
    for (const re of [/^(Receive|Terima)$/, /^(Hand out|Serahkan)$/, /^(New item|Barang baru)$/]) if (await btn(t.page, re).count()) throw new Error(`auditor sees ${re}`);
  });
});

// ── Employee: the APD handed to him shows in My Assets ──
tour("Employee (Fajar)", "08-employee", `fajar.ramadhan@${D}`, DEMO_PW, async (t) => {
  await t.step("APD yang diterima tampil di Aset Saya", async () => { await t.page.goto("/my-assets"); await expect(t.page.getByText(/Helm safety/).first()).toBeVisible(); await t.page.getByText(/Helm safety/).first().scrollIntoViewIfNeeded(); await t.shot("aset-saya-apd"); });
});

// ── Driver: holds a vehicle, records km and logs fuel from My Assets ──
tour("Employee driver (Rudi)", "09-driver", `rudi.hermawan@${D}`, DEMO_PW, async (t) => {
  const { page } = t;
  const myKm = async () => { const j = await page.request.get("/api/me/assets").then((r) => r.json()); const list = Array.isArray(j) ? j : (j.items ?? j.data ?? []); const v = list.find((a: { meterUnit: string }) => a.meterUnit === "Km"); if (!v) throw new Error("no vehicle held"); return Number(v.meterValue ?? 0); };
  await t.step("Catat km dari Aset Saya", async () => {
    const cur = await myKm(); await page.goto("/my-assets"); await btn(page, /^(Record km|Catat km)$/).first().click();
    await page.locator("#mt-value").fill(String(Math.round(cur + 40))); await t.shot("sopir-form-km");
    await drawer(page).getByRole("button", { name: /^(Save reading|Simpan catatan)$/ }).click(); await expect(drawer(page)).toBeHidden();
    return `${cur} → ${Math.round(cur + 40)} km`;
  });
  await t.step("Catat BBM dari Aset Saya", async () => {
    const cur = await myKm(); await page.goto("/my-assets"); await btn(page, /^(Log fuel|Catat BBM)$/).first().click();
    await page.locator("#fu-km").fill(String(Math.round(cur + 3))); await page.locator("#fu-l").fill("28"); await page.locator("#fu-amt").fill("280000"); await page.locator("#fu-st").fill("SPBU 34.172.12");
    await t.shot("sopir-form-bbm"); await save(page); await t.shot("sopir-aset-saya");
  });
});
