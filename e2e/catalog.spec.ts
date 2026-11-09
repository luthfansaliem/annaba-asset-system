import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_CATALOG_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("vendors, models, parts, duplicate and bulk create", () => {
  test.use({ storageState: authFile("admin") });

  test("register a vendor and a model, then use them on an asset", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Cat Cat ${stamp}`, codePrefix: `C${stamp.slice(-4)}` })).json() as { id: string };

    await page.goto("/assets/vendors");
    await page.getByRole("button", { name: "Add Vendor" }).first().click();
    await page.getByRole("dialog").getByLabel("Name").fill(`Vendor ${stamp}`);
    await page.getByRole("dialog").getByLabel("Email").fill("sales@vendor.test");
    await page.getByRole("dialog").getByRole("button", { name: /Save/ }).click();
    await expect(page.getByText("Vendor saved.").first()).toBeVisible();
    await expect(page.getByRole("table").getByText(`Vendor ${stamp}`)).toBeVisible();

    await page.goto("/assets/models");
    await page.getByRole("button", { name: "Add Model" }).first().click();
    await page.getByRole("dialog").getByLabel("Category").selectOption({ label: `Cat Cat ${stamp}` });
    await page.getByRole("dialog").getByLabel("Brand").fill("Lenovo");
    await page.locator("#md-name").fill(`T${stamp}`);
    await page.getByRole("dialog").getByRole("button", { name: /Save/ }).click();
    await expect(page.getByText("Model saved.").first()).toBeVisible();

    await page.goto("/assets");
    await page.getByRole("button", { name: "Add Asset" }).first().click();
    const dlg = page.getByRole("dialog");
    await dlg.getByLabel("Name").first().fill(`Tracked ${stamp}`);
    await dlg.getByLabel("Category").selectOption({ label: `Cat Cat ${stamp}` });
    await dlg.getByLabel("Vendor").selectOption({ label: `Vendor ${stamp}` });
    await dlg.getByLabel("Model", { exact: true }).selectOption({ label: `Lenovo T${stamp}` });
    await dlg.getByRole("button", { name: "Register asset" }).click();
    await expect(page.getByText(`Vendor ${stamp}`).first()).toBeVisible();
    await expect(page.getByText(`Lenovo T${stamp}`).first()).toBeVisible();
  });

  test("add a part, duplicate an asset and create several at once", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Part Cat ${stamp}`, codePrefix: `P${stamp.slice(-4)}` })).json() as { id: string };
    const parent = await (await apiPost(request, "/api/assets", { name: `Server ${stamp}`, categoryId: cat.id, serialNo: `SRV-${stamp}` })).json() as { id: string; tag: string };

    // add a part from the parent's page
    await page.goto(`/assets/${parent.id}`);
    await page.getByRole("button", { name: "Add part" }).click();
    const dlg = page.getByRole("dialog");
    await dlg.getByLabel("Name").first().fill(`Disk ${stamp}`);
    await dlg.getByLabel("Category").selectOption({ label: `Part Cat ${stamp}` });
    await dlg.getByRole("button", { name: "Register asset" }).click();
    await expect(page.getByRole("link", { name: new RegExp(`Disk ${stamp}`) })).toBeVisible();

    // duplicate: same details, no serial number
    await page.getByRole("button", { name: "Duplicate" }).click();
    await expect(page.getByRole("dialog").getByLabel("Serial number")).toHaveValue("");
    await expect(page.getByRole("dialog").getByLabel("Name").first()).toHaveValue(`Server ${stamp}`);
    await page.getByRole("dialog").getByLabel("Name").first().fill(`Server copy ${stamp}`);
    await page.getByRole("dialog").getByRole("button", { name: "Register asset" }).click();
    await expect(page.getByRole("heading", { name: `Server copy ${stamp}` })).toBeVisible();

    // several at once
    await page.goto("/assets");
    await page.getByRole("button", { name: "Create several" }).click();
    const b = page.getByRole("dialog");
    await b.getByLabel("Name").first().fill(`Monitor ${stamp}`);
    await b.getByLabel("Category").selectOption({ label: `Part Cat ${stamp}` });
    await b.getByLabel("How many").fill("1");
    await b.getByRole("button", { name: "Register assets" }).click();
    await expect(b.getByText("Create between 2 and 100 assets at a time.")).toBeVisible();
    await b.getByLabel("How many").fill("3");
    await b.getByLabel("Serial numbers").fill(`M-${stamp}-1\nM-${stamp}-2`);
    await b.getByRole("button", { name: "Register assets" }).click();
    await expect(page.getByText("3 assets registered.").first()).toBeVisible();
    await page.getByLabel("Search assets").fill(`Monitor ${stamp}`);
    await expect(page.locator("tbody tr")).toHaveCount(3);
  });
});
