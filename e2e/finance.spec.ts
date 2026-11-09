import { expect, test } from "@playwright/test";
import { apiPost, authFile, csrf, provisionUser, reauthIfAsked, uiLogin, WEB } from "./helpers";

const stamp = (process.env.E2E_FIN_STAMP ??= Date.now().toString(36).toUpperCase());
const month = new Date().toISOString().slice(0, 7);

test.describe("finance", () => {
  test.use({ storageState: authFile("admin") });

  test("set a policy → run depreciation → the figures show → a second person approves the disposal", async ({ page, request, browser }) => {
    const cat = await apiPost(request, "/api/asset-categories", { name: `Fin Cat ${stamp}`, codePrefix: `Z${stamp.slice(-4)}` });
    expect(cat.status()).toBe(201);
    const made = await apiPost(request, "/api/assets", { name: `Forklift ${stamp}`, categoryId: (await cat.json()).id, status: "InStock", acquisitionCost: 12_000_000, acquisitionDate: `${month}-01` });
    expect(made.status()).toBe(201);
    const asset = await made.json() as { id: string; tag: string; version: number };

    // policy on the asset's Finance tab
    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("tab", { name: "Finance" }).click();
    await page.getByRole("button", { name: "Set policy" }).click();
    await page.getByLabel("Useful life (months)").fill("12");
    await page.getByLabel("Put into use (month)").fill(month);
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(page.getByText("Policy saved.").first()).toBeVisible();
    await expect(page.getByText("Straight line").first()).toBeVisible();

    // the monthly run writes this month's charge
    await page.goto("/finance/depreciation");
    await page.getByRole("button", { name: "Run depreciation" }).click();
    await expect(page.getByRole("dialog", { name: "Depreciation run" })).toBeVisible();
    await page.getByRole("dialog", { name: "Depreciation run" }).getByRole("button", { name: "OK" }).click();
    await page.getByLabel("Search assets").fill(asset.tag);
    const row = page.getByRole("table", { name: "Depreciation entries" }).getByRole("row", { name: new RegExp(asset.tag) });
    await expect(row).toBeVisible();
    await expect(row).toContainText("1,000,000");
    const fin = await (await request.get(`/api/assets/${asset.id}/finance`)).json();
    expect(fin.bookValue).toBe(11_000_000); expect(fin.policyLocked).toBe(true);

    // a second person requests the disposal, the admin approves it
    const stage = await apiPost(request, `/api/assets/${asset.id}/status`, { to: "PendingDisposal", reason: "Replaced", version: (await (await request.get(`/api/assets/${asset.id}`)).json()).version });
    expect(stage.status()).toBe(204);
    const ctx = await browser.newContext({ storageState: { cookies: [], origins: [] } }); const mp = await ctx.newPage();
    const email = `e2e.mgr.${Date.now()}@annabadigital.io`;
    await provisionUser(request, mp, email, "E2E Manager", "Sup3r-Secret!pass-9", "asset_manager");
    await uiLogin(mp, email, "Sup3r-Secret!pass-9");
    await expect(mp).toHaveURL(/\/dashboard/);
    await mp.goto(`/assets/${asset.id}`);
    await mp.getByRole("button", { name: "Request disposal" }).click();
    const dlg = mp.getByRole("dialog", { name: "Request disposal" });
    await dlg.getByLabel("How is it leaving?").selectOption("Sold");
    await dlg.getByLabel("Amount received").fill("10000000");
    await dlg.getByRole("button", { name: "Send request" }).click();
    await expect(mp.getByText("Disposal requested.").first()).toBeVisible();
    // the manager can't approve: no approval permission, so the page isn't offered
    await mp.goto("/finance/disposals");
    await expect(mp.getByRole("button", { name: "Approve" })).toHaveCount(0);
    await ctx.close();

    await page.goto("/finance/disposals");
    const drow = page.getByRole("table", { name: "Disposals" }).getByRole("row", { name: new RegExp(asset.tag) });
    await drow.getByRole("button", { name: "Approve" }).click();
    await page.getByRole("dialog", { name: "Approve disposal" }).getByRole("button", { name: "Approve" }).click();
    await reauthIfAsked(page);
    await expect(page.getByText("Disposal approved.").first()).toBeVisible();
    const after = await (await request.get(`/api/assets/${asset.id}`)).json();
    expect(after.status).toBe("Disposed");
    const disposals = await (await request.get("/api/disposals?status=Approved&pageSize=100")).json();
    const mine = disposals.data.find((d: { assetId: string }) => d.assetId === asset.id);
    expect(mine.bookValue).toBe(11_000_000); expect(mine.gainLoss).toBe(-1_000_000);
  });
});

test.describe("finance corrections", () => {
  test.use({ storageState: authFile("admin") });

  test("a mistake in a closed month is fixed with a correction booked in the current month", async ({ page, request }) => {
    const now = new Date(); const ym = (back: number) => { const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - back, 1)); return d.toISOString().slice(0, 7); };
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Adj Cat ${stamp}`, codePrefix: `Y${stamp.slice(-4)}` })).json() as { id: string };
    const asset = await (await apiPost(request, "/api/assets", { name: `Press ${stamp}`, categoryId: cat.id, status: "InStock", acquisitionCost: 6_000_000, acquisitionDate: `${ym(2)}-01` })).json() as { id: string; tag: string };
    const pol = await request.put(`/api/assets/${asset.id}/finance`, { data: { method: "StraightLine", usefulLifeMonths: 6, residualValue: 0, start: `${ym(2)}-01` }, headers: { "X-CSRF-Token": await csrf(request), Origin: WEB } });
    expect(pol.status()).toBe(200);
    expect((await apiPost(request, "/api/finance/depreciation/run", { period: `${ym(0)}-01` })).status()).toBe(200);
    expect((await apiPost(request, `/api/finance/periods/${ym(2)}-01/close`)).status()).toBe(204);

    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("tab", { name: "Finance" }).click();
    await page.getByRole("button", { name: "Post a correction" }).click();
    const dlg = page.getByRole("dialog", { name: "Post a correction" });
    await dlg.getByRole("button", { name: "Post correction" }).click();
    await expect(dlg.getByText("Choose the closed month this corrects.")).toBeVisible();
    await dlg.getByLabel("Month being corrected").selectOption(`${ym(2)}-01`);
    await dlg.getByLabel("Amount").fill("250000");
    await dlg.getByLabel("Reason").fill("Freight cost was booked late");
    await dlg.getByRole("button", { name: "Post correction" }).click();
    await expect(page.getByText("Correction posted.").first()).toBeVisible();
    await expect(page.getByRole("table", { name: "Corrections" })).toContainText("250,000");
    await expect(page.getByRole("table", { name: "Corrections" })).toContainText("Freight cost was booked late");

    await page.goto("/finance/depreciation");
    await expect(page.getByRole("table", { name: "Corrections booked this month" })).toContainText(asset.tag);
  });
});

test.describe("fiscal depreciation", () => {
  test.use({ storageState: authFile("admin") });

  test("set a tax group on an asset and read it in the fiscal report", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Fis Cat ${stamp}`, codePrefix: `W${stamp.slice(-4)}` })).json() as { id: string };
    const asset = await (await apiPost(request, "/api/assets", { name: `Lathe ${stamp}`, categoryId: cat.id, status: "InStock", acquisitionCost: 48_000_000, acquisitionDate: `${month}-01` })).json() as { id: string; tag: string };

    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("tab", { name: "Finance" }).click();
    await page.getByLabel("Tax group").selectOption("Group1");
    await page.getByLabel("Tax method").selectOption("DecliningBalance");
    await page.getByRole("button", { name: "Save tax policy" }).click();
    await expect(page.getByText("Tax policy saved.").first()).toBeVisible();
    await expect(page.getByText("Tax depreciation so far")).toBeVisible();

    await page.goto("/finance/fiscal");
    await expect(page.getByRole("heading", { name: "Fiscal depreciation", level: 1 })).toBeVisible();
    await expect(page.getByText(/Confirm with your tax advisor/)).toBeVisible();
    const row = page.getByRole("table", { name: "Fiscal depreciation" }).getByRole("row", { name: new RegExp(asset.tag) });
    await expect(row).toBeVisible();
    await expect(row).toContainText("Group 1");
    await expect(row).toContainText((2_000_000 * (12 - new Date().getUTCMonth())).toLocaleString("en-US"));   // from this month to December, 2,000,000 a month
  });
});

test("a plain user cannot reach finance", async ({ browser }) => {
  const ctx = await browser.newContext({ storageState: authFile("member") }); const p = await ctx.newPage();
  await p.goto("/finance/depreciation");
  await expect(p.getByText("Access denied")).toBeVisible();
  expect((await ctx.request.get("/api/finance/summary")).status()).toBe(403);
  await ctx.close();
});
