import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_RPT_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("reports", () => {
  test.use({ storageState: authFile("admin") });

  test("choose a report, see its rows and download it", async ({ page, request }) => {
    const cat = await apiPost(request, "/api/asset-categories", { name: `Rpt Cat ${stamp}`, codePrefix: `Y${stamp.slice(-4)}` });
    const soon = new Date(Date.now() + 5 * 864e5).toISOString().slice(0, 10);
    const made = await apiPost(request, "/api/assets", { name: `Printer ${stamp}`, categoryId: (await cat.json()).id, warrantyUntil: soon });
    const asset = await made.json() as { tag: string };

    await page.goto("/reports");
    await expect(page.getByRole("heading", { name: "Reports" })).toBeVisible();
    await page.getByLabel("Report").selectOption("warranty");
    await expect(page.getByRole("table", { name: "Warranty" })).toContainText(asset.tag);

    await page.getByLabel("Report").selectOption("lost");
    await expect(page.getByRole("table", { name: "Lost, stolen and written off" }).or(page.getByText("Nothing to show"))).toBeVisible();

    await page.getByLabel("Report").selectOption("warranty");
    const [download] = await Promise.all([page.waitForEvent("download"), page.getByRole("link", { name: "Export CSV" }).click()]);
    expect(download.suggestedFilename()).toMatch(/^warranty-\d{8}\.csv$/);
  });
});

test("a plain user cannot reach reports", async ({ browser }) => {
  const ctx = await browser.newContext({ storageState: authFile("member") }); const p = await ctx.newPage();
  await p.goto("/reports");
  await expect(p.getByText("Access denied")).toBeVisible();
  expect((await ctx.request.get("/api/reports/by-holder")).status()).toBe(403);
  await ctx.close();
});
