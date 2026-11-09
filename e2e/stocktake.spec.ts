import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_STOCKTAKE_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("physical count", () => {
  test.use({ storageState: authFile("admin") });

  test("start → scan → finish → resolve the missing one → close", async ({ page, request }) => {
    // a room with two assets
    const loc = await apiPost(request, "/api/locations", { code: `SK-${stamp}`, name: `Count room ${stamp}` });
    expect(loc.status()).toBe(201);
    const cat = await apiPost(request, "/api/asset-categories", { name: `Count Cat ${stamp}`, codePrefix: `T${stamp.slice(-4)}` });
    const catId = (await cat.json()).id;
    const mk = async (name: string) => (await (await apiPost(request, "/api/assets", { name, categoryId: catId, locationId: (await loc.json()).id, status: "InStock" })).json()) as { tag: string; id: string };
    const present = await mk(`Present chair ${stamp}`); const gone = await mk(`Vanished chair ${stamp}`);

    await page.goto("/assets/stocktakes");
    await page.getByRole("button", { name: "Start a count" }).first().click();
    const start = page.getByRole("dialog", { name: "Start a count" });
    await start.getByLabel("Name").fill(`E2E count ${stamp}`);
    await start.getByLabel("Only this location (and what is inside it)").selectOption({ label: `Count room ${stamp}` });
    await start.getByRole("button", { name: "Start count" }).click();
    await expect(page).toHaveURL(/\/assets\/stocktakes\/[0-9a-f-]{36}$/);
    await expect(page.getByRole("heading", { level: 1, name: `E2E count ${stamp}` })).toBeVisible();

    // scan the one that is there (typed, as a USB scanner would), and a tag that doesn't exist
    await page.getByLabel("Asset tag").fill(present.tag);
    await page.getByRole("button", { name: "Count it" }).click();
    await expect(page.getByText(new RegExp(`${present.tag}.*Found`))).toBeVisible();
    await page.getByLabel("Asset tag").fill("NOPE-2026-000001");
    await page.getByRole("button", { name: "Count it" }).click();
    await expect(page.getByRole("alert").filter({ hasText: "No asset has the tag" })).toBeVisible();

    // finish counting: the other one becomes missing and needs a decision; closing is blocked until then
    await page.getByRole("button", { name: "Finish counting" }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Finish counting" }).click();
    await expect(page.getByText("Counting finished.").first()).toBeVisible();
    await page.getByRole("button", { name: "Close count" }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Close count" }).click();
    await expect(page.getByText(/difference\(s\) still need to be resolved/).first()).toBeVisible();

    const row = page.getByRole("table", { name: "Count items" }).getByRole("row", { name: new RegExp(gone.tag) });
    await row.getByRole("button", { name: "Resolve" }).click();
    const dlg = page.getByRole("dialog", { name: "Resolve difference" });
    await dlg.getByLabel("How do you resolve it?").selectOption("MarkedLost");
    await dlg.getByLabel("Why (required)").fill("Searched the whole room twice");
    await dlg.getByRole("button", { name: "Resolve" }).click();
    await expect(page.getByText("Difference resolved.").first()).toBeVisible();

    await page.getByRole("button", { name: "Close count" }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Close count" }).click();
    await expect(page.getByText("Count closed.").first()).toBeVisible();
    await expect(page.getByRole("button", { name: "Count it" })).toHaveCount(0); // closed: no more scanning

    // the register agrees with the decision
    const lost = await (await request.get(`/api/assets/${gone.id}`)).json();
    expect(lost.status).toBe("Lost");
    const ok = await (await request.get(`/api/assets/${present.id}`)).json();
    expect(ok.status).toBe("InStock");

    // the report downloads
    const [download] = await Promise.all([page.waitForEvent("download"), page.getByRole("link", { name: "Export CSV" }).click()]);
    expect(download.suggestedFilename()).toMatch(/^stocktake-\d{8}\.csv$/);
  });

  test("a plain user cannot reach counts", async ({ browser }) => {
    const ctx = await browser.newContext({ storageState: authFile("member") }); const p = await ctx.newPage();
    await p.goto("/assets/stocktakes");
    await expect(p.getByText("Access denied")).toBeVisible();
    expect((await ctx.request.get("/api/stocktakes")).status()).toBe(403);
    await ctx.close();
  });
});
