import { expect, test, type Page } from "@playwright/test";

/**
 * Screenshots for the user guide (docs/asset-management/manual/img), taken from the running demo in Indonesian:
 *   npx playwright test -c e2e-tour/tour.config.ts manual-shots
 * Then rebuild the PDF: node docs/asset-management/manual/build.mjs
 */
const IMG = "docs/asset-management/manual/img";
const ADMIN_PW = process.env.TOUR_ADMIN_PASSWORD ?? "Passw0rd!demo";
const DEMO_PW = process.env.DEMO_USERS_PASSWORD ?? "Demo-Annaba-2026!";

async function login(page: Page, email: string, pw: string) {
  await page.goto("/login");
  await page.locator('input[type="email"]').fill(email);
  await page.locator('input[type="password"]').fill(pw);
  await page.locator('input[type="password"]').press("Enter");
  await page.waitForURL((u) => !u.pathname.startsWith("/login"), { timeout: 20_000 });
}
async function shot(page: Page, name: string) {
  await page.waitForLoadState("networkidle").catch(() => {});
  await page.waitForTimeout(700);
  await page.screenshot({ path: `${IMG}/${name}.png` });
}
async function assetId(page: Page, name: RegExp) {
  const j = await (await page.request.get("/api/assets?q=DEM&pageSize=50")).json();
  return (j.data as { id: string; name: string }[]).find((a) => name.test(a.name))!.id;
}
async function stockId(page: Page, code: string) {
  const j = await (await page.request.get(`/api/stock/items?q=${code}`)).json();
  return (j.data as { id: string; code: string }[]).find((i) => i.code === code)!.id;
}

test("guide screenshots: GA staff (super admin)", async ({ page }) => {
  await login(page, "sarah.wijaya@annabadigital.io", ADMIN_PW);
  await page.goto("/dashboard"); await shot(page, "dasbor");
  await page.goto("/assets"); await shot(page, "daftar-aset");

  const car = await assetId(page, /Avanza B 1000/);
  await page.goto(`/assets/${car}`); await shot(page, "detail-aset");
  await page.getByRole("tab", { name: "Meter & dokumen" }).click(); await shot(page, "kendaraan-meter-dokumen");
  await page.getByRole("button", { name: "Catat pengisian" }).click(); await expect(page.getByRole("dialog")).toBeVisible();
  await page.locator("#fu-km").fill("28620"); await page.locator("#fu-l").fill("30"); await page.locator("#fu-amt").fill("300.000"); await page.locator("#fu-st").fill("SPBU 34.172.12 Cikarang");
  await shot(page, "form-catat-bbm");
  await page.getByRole("dialog").getByRole("button", { name: "Batal" }).click();

  await page.goto("/assets/renewals"); await shot(page, "masa-berlaku");
  await page.goto("/assets/fuel"); await shot(page, "catatan-bbm");

  await page.goto("/stock"); await shot(page, "stok-barang");
  await page.getByRole("button", { name: "Serahkan" }).first().click(); await expect(page.getByRole("dialog")).toBeVisible();
  const helm = await stockId(page, "APD-HELM");
  await expect.poll(() => page.locator("#sm-item option").count()).toBeGreaterThan(1);
  await page.locator("#sm-item").selectOption(helm);
  await expect.poll(() => page.locator("#sm-loc option").count()).toBeGreaterThan(1);
  await page.locator("#sm-loc").selectOption({ index: 1 }); await page.locator("#sm-qty").fill("1");
  await page.locator("#sm-who").fill("Fajar"); await page.waitForTimeout(800);
  await shot(page, "form-serahkan-stok");
  await page.getByRole("dialog").getByRole("button", { name: "Batal" }).click();
  await page.goto(`/stock/${helm}`); await shot(page, "stok-detail");
});

test("guide screenshots: driver (employee holding a vehicle)", async ({ page }) => {
  await login(page, "rudi.hermawan@demo.annabadigital.io", DEMO_PW);
  await page.goto("/my-assets"); await shot(page, "aset-saya");
});

// Sharper captures for the sales deck (docs/asset-management/presentasi): twice the pixels, cropped and resized when the deck is built.
test.describe("deck screenshots", () => {
  test.use({ deviceScaleFactor: 2 });
  const DECK = process.env.DECK_IMG ?? ".demo/deck-img";
  const snap = async (page: Page, name: string) => { await page.waitForLoadState("networkidle").catch(() => {}); await page.waitForTimeout(700); await page.screenshot({ path: `${DECK}/${name}.png` }); };
  test("GA staff", async ({ page }) => {
    await login(page, "sarah.wijaya@annabadigital.io", ADMIN_PW);
    await page.goto("/dashboard"); await snap(page, "dasbor");
    await page.goto(`/assets/${await assetId(page, /Avanza B 1000/)}`);
    await page.getByRole("tab", { name: "Meter & dokumen" }).click(); await snap(page, "kendaraan");
    await page.goto("/stock"); await snap(page, "stok");
  });
  test("driver", async ({ page }) => {
    await login(page, "rudi.hermawan@demo.annabadigital.io", DEMO_PW);
    await page.goto("/my-assets"); await snap(page, "aset-saya");
  });
});
