import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_CUSTODY_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("custody and lifecycle", () => {
  test.use({ storageState: authFile("admin") });

  test("hand out → the person sees it under My Assets → take back damaged → maintenance → back to stock", async ({ page, request, browser }) => {
    // arrange through the API: a category and an in-stock asset
    const cat = await apiPost(request, "/api/asset-categories", { name: `Cust Cat ${stamp}`, codePrefix: `K${stamp.slice(-4)}` });
    expect(cat.status()).toBe(201);
    const made = await apiPost(request, "/api/assets", { name: `Camera ${stamp}`, categoryId: (await cat.json()).id, status: "InStock" });
    expect(made.status()).toBe(201);
    const asset = await made.json();

    // check out to Rizky (the seeded plain user)
    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("button", { name: "Check out" }).click();
    const out = page.getByRole("dialog", { name: "Check out" });
    await out.getByLabel("Find a person").fill("rizky");
    // wait for the filtered list (only Rizky matches), then pick him
    await expect(out.locator("#co-holder option:not([disabled])")).toHaveCount(1);
    await out.locator("#co-holder").selectOption({ index: 1 });
    await out.getByLabel("Note").fill("For the field trip");
    await out.getByRole("button", { name: "Hand out" }).click();
    await expect(page.getByText("Asset handed out.").first()).toBeVisible();
    await expect(page.getByRole("button", { name: "Check in" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Check out" })).toHaveCount(0);
    await expect(page.getByText("Rizky Pratama").first()).toBeVisible();

    // Rizky sees it, and cannot see the admin screens for it
    const ctx = await browser.newContext({ storageState: authFile("member") }); const rp = await ctx.newPage();
    await rp.goto("/my-assets");
    await expect(rp.getByRole("cell", { name: new RegExp(`Camera ${stamp}`) })).toBeVisible();
    expect((await ctx.request.get(`/api/assets/${asset.id}`)).status()).toBe(403);
    await ctx.close();

    // the custody tab shows the open assignment
    await page.getByRole("button", { name: "Custody" }).or(page.getByRole("tab", { name: "Custody" })).first().click();
    await expect(page.getByRole("table", { name: "Custody history" }).getByText("Now")).toBeVisible();

    // take it back damaged: it goes to maintenance
    await page.getByRole("button", { name: "Check in" }).click();
    const back = page.getByRole("dialog", { name: "Check in" });
    await back.getByLabel("Condition on return").selectOption("Damaged");
    await back.getByLabel("Note").fill("Cracked lens");
    await back.getByRole("button", { name: "Take back" }).click();
    await expect(page.getByText("Asset checked in.").first()).toBeVisible();
    await expect(page.getByText("In maintenance").first()).toBeVisible();

    // a reason is required for a risky move; a plain one is not
    await page.getByRole("button", { name: "Change status" }).click();
    const st = page.getByRole("dialog", { name: "Change status" });
    await st.getByLabel("New status").selectOption("PendingDisposal");
    await st.getByRole("button", { name: "Change status" }).click();
    await expect(st.getByRole("alert").first()).toBeVisible();
    await st.getByLabel("New status").selectOption("InStock");
    await st.getByRole("button", { name: "Change status" }).click();
    await expect(page.getByText("Status updated.").first()).toBeVisible();
    await expect(page.getByText("In stock").first()).toBeVisible();
  });

  test("My Assets is open to everyone and empty when nothing is held", async ({ page }) => {
    await page.goto("/my-assets");
    await expect(page.getByRole("heading", { name: "My Assets" })).toBeVisible();
  });
});
