import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_FILES_STAMP ??= Date.now().toString(36).toUpperCase());
// a real 1x1 PNG, scaled up in the header so it passes the 16 px minimum the server asks of a photo
const PNG = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAGUlEQVR4nO3BAQ0AAADCoPdPbQ8HFAAAAPBuEEAAAXn9yQ8AAAAASUVORK5CYII=", "base64");

test.describe("asset files", () => {
  test.use({ storageState: authFile("admin") });

  test("add a photo and a document, make the photo the cover, then remove the document", async ({ page, request }) => {
    const cat = await apiPost(request, "/api/asset-categories", { name: `File Cat ${stamp}`, codePrefix: `F${stamp.slice(-4)}` });
    const made = await apiPost(request, "/api/assets", { name: `Drill ${stamp}`, categoryId: (await cat.json()).id });
    const asset = await made.json() as { id: string };

    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("tab", { name: "Files" }).click();
    await page.locator("#fl-input").setInputFiles({ name: "front.png", mimeType: "image/png", buffer: PNG });
    await expect(page.getByText("File added.").first()).toBeVisible();
    await expect(page.getByText("★ Cover")).toBeVisible();

    await page.getByLabel("Description (optional)").fill("Warranty card");
    await page.locator("#fl-input").setInputFiles({ name: "warranty.pdf", mimeType: "application/pdf", buffer: Buffer.from("%PDF-1.4\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF") });
    await expect(page.getByRole("table", { name: "Documents" })).toContainText("warranty.pdf");

    // a document with the wrong contents is refused by the server
    await page.locator("#fl-input").setInputFiles({ name: "fake.pdf", mimeType: "application/pdf", buffer: Buffer.from("not a pdf at all") });
    await expect(page.getByRole("alert").filter({ hasText: /contents don't match/ })).toBeVisible();

    // the cover shows on the register
    await page.goto("/assets");
    await page.getByLabel("Search assets").fill(`Drill ${stamp}`);
    await expect(page.locator("tbody img").first()).toBeVisible();

    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("tab", { name: "Files" }).click();
    await page.getByRole("button", { name: "Remove warranty.pdf" }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Remove", exact: true }).last().click();
    await expect(page.getByText("File removed.").first()).toBeVisible();
    await expect(page.getByRole("table", { name: "Documents" })).toHaveCount(0);
  });
});
