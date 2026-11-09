import { expect, test } from "@playwright/test";
import { apiPost, authFile, provisionUser, reauthIfAsked, uiLogin } from "./helpers";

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

test("a plain user cannot reach finance", async ({ browser }) => {
  const ctx = await browser.newContext({ storageState: authFile("member") }); const p = await ctx.newPage();
  await p.goto("/finance/depreciation");
  await expect(p.getByText("Access denied")).toBeVisible();
  expect((await ctx.request.get("/api/finance/summary")).status()).toBe(403);
  await ctx.close();
});
