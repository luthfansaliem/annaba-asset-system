import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_TRANSFER_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("transfer and handover receipt", () => {
  test.use({ storageState: authFile("admin") });

  test("pass an asset to someone else, who confirms the receipt", async ({ page, request, browser }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Tr Cat ${stamp}`, codePrefix: `X${stamp.slice(-4)}` })).json() as { id: string };
    const asset = await (await apiPost(request, "/api/assets", { name: `Tablet ${stamp}`, categoryId: cat.id })).json() as { id: string; version: number };
    const people = await (await request.get("/api/assets/holders?q=rizky")).json() as { id: string }[];
    const out = await apiPost(request, `/api/assets/${asset.id}/check-out`, { holderUserId: people[0].id, condition: "Good", version: asset.version });
    expect(out.status()).toBe(200);

    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("button", { name: "Transfer" }).click();
    const dlg = page.getByRole("dialog", { name: "Transfer" });
    await dlg.getByLabel("Find a person").fill("daniel");
    await expect(dlg.locator("#tr-to option:not([disabled])")).toHaveCount(1);
    await dlg.locator("#tr-to").selectOption({ index: 1 });
    await dlg.getByLabel("Note").fill("Moving to the IT team");
    await dlg.getByRole("button", { name: "Transfer" }).click();
    await expect(page.getByText("Asset transferred.").first()).toBeVisible();
    await expect(page.getByText("Daniel Tan").first()).toBeVisible();

    // the custody history keeps both hand-overs, each with its own receipt
    await page.getByRole("tab", { name: "Custody" }).click();
    const hist = page.getByRole("table", { name: "Custody history" });
    await expect(hist.getByRole("link", { name: /^BA-/ })).toHaveCount(2);
    await expect(hist).toContainText("transferred from Rizky Pratama");

    // Rizky no longer has it; Daniel does, and confirms the receipt
    const rizky = await browser.newContext({ storageState: authFile("member") }); const rp = await rizky.newPage();
    await rp.goto("/my-assets");
    await expect(rp.getByRole("cell", { name: new RegExp(`Tablet ${stamp}`) })).toHaveCount(0);
    await rizky.close();

    const daniel = await browser.newContext({ storageState: authFile("userAdmin") }); const dp = await daniel.newPage();
    await dp.goto("/my-assets");
    const row = dp.getByRole("row", { name: new RegExp(`Tablet ${stamp}`) });
    await expect(row).toContainText("Not confirmed yet");
    await row.getByRole("link", { name: /^BA-/ }).click();
    await expect(dp.getByRole("heading", { name: "Handover receipt" }).first()).toBeVisible();
    await expect(dp.locator(".receipt")).toContainText(`Tablet ${stamp}`);
    await expect(dp.locator(".receipt")).toContainText("Rizky Pratama passed the asset below to Daniel Tan.");
    await dp.getByRole("button", { name: "Confirm receipt" }).click();
    await expect(dp.getByText("Thank you. Receipt confirmed.").first()).toBeVisible();
    await expect(dp.locator(".receipt-ok")).toBeVisible();
    await expect(dp.getByRole("button", { name: "Confirm receipt" })).toHaveCount(0);
    await daniel.close();
  });
});
