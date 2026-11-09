import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_ANALYTICS_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("analytics", () => {
  test.use({ storageState: authFile("admin") });

  test("each module has an analytics page and the dashboard shows asset figures, not user information", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Ana Cat ${stamp}`, codePrefix: `N${stamp.slice(-4)}` })).json() as { id: string };
    for (let i = 0; i < 3; i++) expect((await apiPost(request, "/api/assets", { name: `Analytics item ${i} ${stamp}`, categoryId: cat.id, status: "InStock", acquisitionCost: 1_000_000 })).status()).toBe(201);

    // dashboard: asset analytics only
    await page.goto("/dashboard");
    await expect(page.getByRole("heading", { name: /Good (morning|afternoon|evening)/, level: 1 })).toBeVisible();   // the greeting is back
    await expect(page.getByText("Assets with you")).toBeVisible();
    await expect(page.getByRole("heading", { name: "Register" })).toBeVisible();
    await expect(page.getByText("Active assets").first()).toBeVisible();
    for (const userInfo of ["Total Users", "Active Users", "Suspended Users", "User Growth", "Login Activity", "Recent Registrations", "Role Distribution", "Quick Actions"]) await expect(page.getByText(userInfo, { exact: true })).toHaveCount(0);

    // register analytics: tabs per module
    await page.getByRole("link", { name: "Open analytics" }).first().click();
    await expect(page).toHaveURL(/\/assets\/analytics/);
    await expect(page.getByRole("heading", { name: "Asset analytics" })).toBeVisible();
    await expect(page.getByRole("img", { name: "Assets by category" }).or(page.getByRole("list", { name: "Assets by category" }))).toBeVisible();
    await expect(page.getByRole("list", { name: "Assets by category" })).toContainText(`Ana Cat ${stamp}`);
    await page.getByRole("tab", { name: "Custody" }).click();
    await expect(page.getByText("Held right now", { exact: true }).first()).toBeVisible();
    await page.getByRole("tab", { name: "Stocktake" }).click();
    await expect(page.getByText("Latest accuracy", { exact: true })).toBeVisible();

    await page.goto("/maintenance/analytics");
    await expect(page.getByRole("heading", { name: "Maintenance analytics" })).toBeVisible();
    await expect(page.getByText("Open work", { exact: true })).toBeVisible();
    await page.goto("/finance/analytics");
    await expect(page.getByRole("heading", { name: "Finance analytics" })).toBeVisible();
    await expect(page.getByText("Depreciating assets", { exact: true })).toBeVisible();

    // the menu offers each page
    const nav = page.getByRole("navigation", { name: "Main navigation" });
    await expect(nav.getByRole("link", { name: "Analytics" }).first()).toBeVisible();
  });

  test("a plain user sees their own assets on the dashboard and nothing organisation-wide", async ({ browser }) => {
    const ctx = await browser.newContext({ storageState: authFile("member") }); const p = await ctx.newPage();
    await p.goto("/dashboard");
    await expect(p.getByRole("heading", { name: /Good (morning|afternoon|evening)/, level: 1 })).toBeVisible();
    await expect(p.getByText("Assets with you")).toBeVisible();
    await expect(p.getByText("Your role has no organisation-wide asset data.")).toBeVisible();
    for (const path of ["register", "custody", "stocktake", "maintenance", "finance"]) expect((await ctx.request.get(`/api/analytics/${path}`)).status(), path).toBe(403);
    await p.goto("/finance/analytics");
    await expect(p.getByText("Access denied")).toBeVisible();
    await ctx.close();
  });
});
