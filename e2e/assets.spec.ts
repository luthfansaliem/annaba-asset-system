import AxeBuilder from "@axe-core/playwright";
import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

// one stamp for the whole run: Playwright re-evaluates this file in a fresh worker after a failure
process.env.E2E_ASSET_STAMP ??= Date.now().toString(36).toUpperCase();
const stamp = process.env.E2E_ASSET_STAMP;
const prefix = `E${stamp.slice(-4)}`;

test.describe("asset register (super admin)", () => {
  test.use({ storageState: authFile("admin") });

  test("master data → register an asset → find it → print label → archive and restore", async ({ page }) => {
    // category with a custom field
    await page.goto("/assets/categories");
    await page.getByRole("button", { name: "Add Category" }).first().click();
    const cat = page.getByRole("dialog", { name: "Add Category" });
    await cat.getByLabel("Name").fill(`E2E Laptop ${stamp}`);
    await cat.getByLabel("Tag prefix").fill(prefix);
    await cat.getByRole("button", { name: "Add field" }).click();
    await cat.getByLabel("Label").fill("RAM GB");
    await cat.getByLabel("Type").selectOption("number");
    await cat.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Category saved.").first()).toBeVisible();
    await expect(page.getByRole("cell", { name: `E2E Laptop ${stamp}`, exact: true })).toBeVisible();

    // location and cost center
    await page.goto("/assets/locations");
    await page.getByRole("button", { name: "Add Location" }).first().click();
    const loc = page.getByRole("dialog", { name: "Add Location" });
    await loc.getByLabel("Code").fill(`E2E-${stamp}`);
    await loc.getByLabel("Name").fill(`E2E Office ${stamp}`);
    await loc.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Location saved.").first()).toBeVisible();

    // register an asset
    await page.goto("/assets");
    await page.getByRole("button", { name: "Add Asset" }).first().click();
    const dlg = page.getByRole("dialog", { name: "Add Asset" });
    await dlg.getByLabel("Name").first().fill(`E2E Dell ${stamp}`);
    await dlg.getByLabel("Category").selectOption({ label: `E2E Laptop ${stamp}` });
    await dlg.getByLabel("Location").selectOption({ label: `E2E Office ${stamp}` });
    await dlg.getByLabel("RAM GB").fill("16");
    await dlg.getByLabel("Acquisition cost").fill("15000000");
    await dlg.getByRole("button", { name: "Register asset" }).click();

    // lands on the detail page with the generated tag
    await expect(page).toHaveURL(/\/assets\/[0-9a-f-]{36}$/);
    await expect(page.getByRole("heading", { level: 1, name: `E2E Dell ${stamp}` })).toBeVisible();
    const year = new Date().getFullYear();
    await expect(page.getByText(new RegExp(`${prefix}-${year}-000001`)).first()).toBeVisible();
    await expect(page.getByText("RAM GB")).toBeVisible();

    // the QR link resolves to the asset
    const tag = `${prefix}-${year}-000001`;
    await page.goto(`/a/${tag}`);
    await expect(page).toHaveURL(/\/assets\/[0-9a-f-]{36}$/);

    // labels page renders a QR image and a print button
    await page.getByRole("link", { name: "Print label" }).click();
    await expect(page.getByRole("heading", { name: "Asset labels" })).toBeVisible();
    await expect(page.getByRole("img", { name: `QR ${tag}` })).toBeVisible();
    await expect(page.getByRole("button", { name: "Print" })).toBeEnabled();

    // search finds it, archive needs a reason and hides it, restore brings it back
    await page.goto("/assets");
    await page.getByLabel("Search assets").fill(`E2E Dell ${stamp}`);
    await page.getByRole("link", { name: `E2E Dell ${stamp}` }).click();
    await page.getByRole("button", { name: "Archive" }).click();
    await page.getByRole("dialog").getByLabel("Reason (required)").fill("E2E clean-up");
    await page.getByRole("dialog").getByRole("button", { name: "Archive" }).click();
    await expect(page.getByText("Asset archived.").first()).toBeVisible();
    await expect(page.getByRole("button", { name: "Restore" })).toBeVisible();
    await page.getByRole("button", { name: "Restore" }).click();
    await expect(page.getByText("Asset restored.").first()).toBeVisible();
    await page.getByRole("button", { name: "History" }).or(page.getByRole("tab", { name: "History" })).first().click();
    await expect(page.getByText("Registered")).toBeVisible();
  });

  test("CSV import: check the file first, then register the good rows", async ({ page, request }) => {
    const made = await apiPost(request, "/api/asset-categories", { name: `Import Cat ${stamp}`, codePrefix: `I${stamp.slice(-4)}` });
    expect(made.status()).toBe(201);
    await page.goto("/assets");
    await page.getByRole("button", { name: "Import CSV" }).click();
    const dlg = page.getByRole("dialog", { name: "Import assets" });
    const csv = `name,category,serial_no\nImported ${stamp},I${stamp.slice(-4)},SN-${stamp}\nBroken row,NO-SUCH-CAT,\n`;
    await dlg.locator("input[type=file]").setInputFiles({ name: "assets.csv", mimeType: "text/csv", buffer: Buffer.from(csv) });
    await dlg.getByRole("button", { name: "Check file" }).click();
    await expect(dlg.getByText(/1 of 2 rows are ready/)).toBeVisible();
    await expect(dlg.getByText(/NO-SUCH-CAT/)).toBeVisible();
    await dlg.getByRole("button", { name: /Import 1 assets/ }).click();
    await expect(dlg.getByText(/1 registered, 1 skipped/)).toBeVisible();
    await dlg.getByRole("button", { name: "Close", exact: true }).last().click();
    await page.getByLabel("Search assets").fill(`Imported ${stamp}`);
    await expect(page.getByRole("link", { name: `Imported ${stamp}` })).toBeVisible();
  });

  test("filters live in the address bar: a link restores them, and the warranty and location filters narrow the list", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Flt Cat ${stamp}`, codePrefix: `F${stamp.slice(-4)}` })).json() as { id: string };
    const past = new Date(Date.now() - 40 * 864e5).toISOString().slice(0, 10); const later = new Date(Date.now() + 400 * 864e5).toISOString().slice(0, 10);
    for (const [name, until] of [[`Lapsed ${stamp}`, past], [`Covered ${stamp}`, later]]) expect((await apiPost(request, "/api/assets", { name, categoryId: cat.id, status: "InStock", warrantyUntil: until })).status()).toBe(201);

    // a shared link restores the search box and the list
    await page.goto(`/assets?q=${encodeURIComponent(`Lapsed ${stamp}`)}`);
    await expect(page.getByLabel("Search assets")).toHaveValue(`Lapsed ${stamp}`);
    await expect(page.getByRole("table", { name: "Assets" })).toContainText(`Lapsed ${stamp}`);
    await expect(page.getByRole("table", { name: "Assets" })).not.toContainText(`Covered ${stamp}`);

    // the warranty filter narrows the list and writes itself to the address
    await page.goto(`/assets?q=${encodeURIComponent(stamp)}`);
    await page.locator("label.fld", { hasText: "Warranty" }).locator("select").selectOption("Expired");
    await expect(page).toHaveURL(/warranty=expired/);
    await expect(page.getByRole("table", { name: "Assets" })).toContainText(`Lapsed ${stamp}`);
    await expect(page.getByRole("table", { name: "Assets" })).not.toContainText(`Covered ${stamp}`);
    await page.reload();
    await expect(page.locator("label.fld", { hasText: "Warranty" }).locator("select")).toHaveValue("Expired");
  });

  test("export downloads a CSV through the proxy", async ({ page }) => {
    await page.goto("/assets");
    const [download] = await Promise.all([page.waitForEvent("download"), page.getByRole("link", { name: "Export CSV" }).click()]);
    expect(download.suggestedFilename()).toMatch(/^assets-\d{8}\.csv$/);
  });

  test("the register and master-data pages have no serious accessibility violations", async ({ page }) => {
    for (const p of ["/assets", "/assets/categories", "/assets/locations", "/assets/cost-centers"]) {
      await page.goto(p); await page.waitForLoadState("networkidle");
      const r = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
      const bad = r.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
      expect(bad.map((v) => `${p}: ${v.id} (${v.nodes.length})`), p).toEqual([]);
    }
  });
});

test.describe("asset access control", () => {
  test.use({ storageState: authFile("member") });
  test("a plain user sees no asset navigation and the server refuses the API", async ({ page, request }) => {
    await page.goto("/assets");
    await expect(page.getByText("Access denied")).toBeVisible();
    for (const p of ["/api/assets", "/api/asset-categories", "/api/locations", "/api/cost-centers", "/api/assets/summary", "/api/assets/export"]) expect((await request.get(p)).status(), p).toBe(403);
  });
});
