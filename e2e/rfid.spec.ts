import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_RFID_STAMP ??= Date.now().toString(36).toUpperCase());
const hex = (n: number) => `E2801160${n.toString(16).toUpperCase().padStart(16, "0")}`;

test.describe("rfid tags", () => {
  test.use({ storageState: authFile("admin") });

  test("pair a tag on an asset, find the asset by the tag's code in the register, then replace the tag", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Rfid Cat ${stamp}`, codePrefix: `T${stamp.slice(-4)}` })).json() as { id: string };
    const made = await apiPost(request, "/api/assets", { name: `Chip asset ${stamp}`, categoryId: cat.id, status: "InStock" });
    expect(made.status()).toBe(201);
    const asset = await made.json() as { id: string };
    const first = hex(Date.now()); const second = hex(Date.now() + 1);

    await page.goto(`/assets/${asset.id}`);
    await expect(page.getByText("No RFID tag is paired with this asset.")).toBeVisible();
    await page.getByRole("button", { name: "Pair tag" }).click();
    const dlg = page.getByRole("dialog", { name: "Pair tag" });
    await dlg.getByLabel("Tag code").fill(first.toLowerCase());
    await dlg.getByRole("button", { name: "Pair tag" }).click();
    await expect(page.getByText(first, { exact: true })).toBeVisible();       // cleaned to upper case

    // the register finds the asset by the code
    await page.goto(`/assets?q=${first}`);
    await expect(page.getByRole("table", { name: "Assets" })).toContainText(`Chip asset ${stamp}`);

    // replacing retires the old chip
    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("button", { name: "Replace tag" }).click();
    const rep = page.getByRole("dialog", { name: "Replace tag" });
    await rep.getByLabel("Tag code").fill(second);
    await rep.getByRole("button", { name: "Replace tag" }).click();
    await expect(page.getByText(second, { exact: true })).toBeVisible();
    await expect(page.getByText("1 replaced or retired")).toBeVisible();

    // a code that was used can't go to another asset
    const other = await (await apiPost(request, "/api/assets", { name: `Other chip asset ${stamp}`, categoryId: cat.id, status: "InStock" })).json() as { id: string };
    expect((await apiPost(request, `/api/assets/${other.id}/identifiers`, { epc: first })).status()).toBe(409);
  });

  test("a code that is not a tag code says why, in the dialog", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Rfid Bad ${stamp}`, codePrefix: `B${stamp.slice(-4)}` })).json() as { id: string };
    const asset = await (await apiPost(request, "/api/assets", { name: `Bad code asset ${stamp}`, categoryId: cat.id, status: "InStock" })).json() as { id: string };
    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("button", { name: "Pair tag" }).click();
    const dlg = page.getByRole("dialog", { name: "Pair tag" });
    await dlg.getByLabel("Tag code").fill("IT-2026-000001");   // an asset tag is not a chip code
    await dlg.getByRole("button", { name: "Pair tag" }).click();
    await expect(dlg.getByRole("alert")).toContainText("8 to 64 hexadecimal characters");
    await expect(dlg.getByRole("alert")).not.toContainText("Please correct the highlighted fields");
  });

  test("a plain user cannot pair tags", async ({ browser }) => {
    const ctx = await browser.newContext({ storageState: authFile("member") });
    expect((await apiPost(ctx.request, "/api/assets/00000000-0000-0000-0000-000000000000/identifiers", { epc: hex(1) })).status()).toBe(403);
    await ctx.close();
  });
});
