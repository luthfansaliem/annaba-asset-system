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

  test("a spot check counts only a share, and a count can be scheduled", async ({ page, request }) => {
    const loc = await (await apiPost(request, "/api/locations", { code: `SP-${stamp}`, name: `Spot room ${stamp}` })).json() as { id: string };
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Spot Cat ${stamp}`, codePrefix: `P${stamp.slice(-4)}` })).json() as { id: string };
    for (let i = 0; i < 4; i++) expect((await apiPost(request, "/api/assets", { name: `Spot desk ${i} ${stamp}`, categoryId: cat.id, locationId: loc.id, status: "InStock" })).status()).toBe(201);

    await page.goto("/assets/stocktakes");
    await page.getByRole("button", { name: "Start a count" }).first().click();
    const start = page.getByRole("dialog", { name: "Start a count" });
    await start.getByLabel("Name").fill(`Spot check ${stamp}`);
    await start.getByLabel("Only this location (and what is inside it)").selectOption({ label: `Spot room ${stamp}` });
    await start.getByLabel("Spot check: share of assets to count (%)").fill("150");
    await start.getByRole("button", { name: "Start count" }).click();
    await expect(start.getByText("Use 1–100 percent (leave empty to count everything).")).toBeVisible();
    await start.getByLabel("Spot check: share of assets to count (%)").fill("50");
    await start.getByRole("button", { name: "Start count" }).click();
    await expect(page).toHaveURL(/\/assets\/stocktakes\/[0-9a-f-]{36}$/);
    const id = page.url().split("/").pop()!;
    const sum = await (await request.get(`/api/stocktakes/${id}`)).json();
    expect(sum.expected).toBe(2); expect(sum.samplePercent).toBe(50); expect(sum.scopeTotal).toBe(4);

    // tidy up so the next test can start its own count
    expect((await apiPost(request, `/api/stocktakes/${id}/finish-counting`)).status()).toBe(200);
    const items = (await (await request.get(`/api/stocktakes/${id}/items?pageSize=100`)).json()).data as { id: string }[];
    for (const it of items) expect((await apiPost(request, `/api/stocktakes/${id}/items/${it.id}/resolve`, { resolution: "Explained", note: "Spot check clean-up" })).status()).toBe(204);
    expect((await apiPost(request, `/api/stocktakes/${id}/close`)).status()).toBe(204);

    // scheduling: a count due in three months, shown in the list
    await page.goto("/assets/stocktakes");
    await page.getByRole("button", { name: "Schedule a count" }).click();
    const dlg = page.getByRole("dialog", { name: "Schedule a count" });
    await dlg.getByLabel("Name").fill(`Quarterly spot check ${stamp}`);
    await dlg.getByLabel("Repeat every (months)").fill("3");
    const future = new Date(Date.now() + 90 * 86400_000).toISOString().slice(0, 10);
    await dlg.getByLabel("Next count on").fill(future);
    await dlg.getByLabel("Only this location (and what is inside it)").selectOption({ label: `Spot room ${stamp}` });
    await dlg.getByLabel("Spot check: share of assets to count (%)").fill("25");
    await dlg.getByRole("button", { name: "Save schedule" }).click();
    await expect(page.getByText("Schedule saved.").first()).toBeVisible();
    const row = page.getByRole("table", { name: "Scheduled counts" }).getByRole("row", { name: new RegExp(`Quarterly spot check ${stamp}`) });
    await expect(row).toContainText("Spot check: 25%");
    await expect(row).toContainText("3 months");

    await row.getByRole("button", { name: /^Remove/ }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Remove", exact: true }).last().click();
    await expect(page.getByText("Schedule removed.").first()).toBeVisible();
    await expect(page.getByRole("table", { name: "Scheduled counts" })).toHaveCount(0);
  });

  test("scans taken offline are kept on the device and sent when the connection is back", async ({ page, context, request }) => {
    const loc = await (await apiPost(request, "/api/locations", { code: `OF-${stamp}`, name: `Offline room ${stamp}` })).json() as { id: string };
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Off Cat ${stamp}`, codePrefix: `O${stamp.slice(-4)}` })).json() as { id: string };
    const mk = async (n: string) => (await (await apiPost(request, "/api/assets", { name: `${n} ${stamp}`, categoryId: cat.id, locationId: loc.id, status: "InStock" })).json()) as { tag: string };
    const a = await mk("Offline one"); const b = await mk("Offline two");
    const st = await (await apiPost(request, "/api/stocktakes", { name: `Offline count ${stamp}`, locationId: loc.id })).json() as { id: string };

    await page.goto(`/assets/stocktakes/${st.id}`);
    await expect(page.getByRole("heading", { level: 1, name: `Offline count ${stamp}` })).toBeVisible();
    await context.setOffline(true);
    await expect(page.getByText("You are offline")).toBeVisible();
    for (const tag of [a.tag, b.tag]) { await page.getByLabel("Asset tag").fill(tag); await page.getByRole("button", { name: "Count it" }).click(); }
    await expect(page.getByText(new RegExp(`${b.tag} is saved on this device`))).toBeVisible();
    await expect(page.getByRole("status").filter({ hasText: "saved on this device" }).first()).toContainText("2");

    // reload-proof: the queue is on the device (page memory is not needed)
    await context.setOffline(false);
    await expect(page.getByText("You are offline")).toHaveCount(0);
    await expect(page.getByText("Scans waiting to be sent")).toHaveCount(0, { timeout: 20_000 });
    const sum = await (await request.get(`/api/stocktakes/${st.id}`)).json();
    expect(sum.found).toBe(2); expect(sum.pending).toBe(0);

    // tidy up for the next test
    expect((await apiPost(request, `/api/stocktakes/${st.id}/close`)).status()).toBe(204);
  });
});
