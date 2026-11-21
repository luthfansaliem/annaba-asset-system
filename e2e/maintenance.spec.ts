import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_MNT_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("maintenance", () => {
  test.use({ storageState: authFile("admin") });

  test("raise → start → tick → cost → complete → close, and the asset follows", async ({ page, request }) => {
    const cat = await apiPost(request, "/api/asset-categories", { name: `Mnt Cat ${stamp}`, codePrefix: `W${stamp.slice(-4)}` });
    expect(cat.status()).toBe(201);
    const made = await apiPost(request, "/api/assets", { name: `Generator ${stamp}`, categoryId: (await cat.json()).id, status: "InStock" });
    const asset = await made.json() as { id: string; tag: string };

    await page.goto("/maintenance");
    await page.getByRole("button", { name: "New work order" }).first().click();
    const dlg = page.getByRole("dialog", { name: "New work order" });
    await dlg.getByLabel("Find the asset").fill(`Generator ${stamp}`);
    await expect(dlg.locator("#wo-asset option:not([disabled])")).toHaveCount(1); // only the filtered match is left
    await dlg.locator("#wo-asset").selectOption({ index: 1 });
    await dlg.getByLabel("What needs doing?").fill(`Generator will not start ${stamp}`);
    await dlg.getByLabel("Priority").selectOption("High");
    await dlg.getByLabel("Checklist (one step per line)").fill("Check fuel\nReplace spark plug");
    await dlg.getByRole("button", { name: "Create" }).click();
    await expect(page).toHaveURL(/\/maintenance\/[0-9a-f-]{36}$/);
    await expect(page.getByText(/^WO-\d{4}-\d{6} · Generator will not start/)).toBeVisible();

    // start: the shelved asset goes into maintenance
    await page.getByRole("button", { name: "Start" }).first().click();
    await page.getByRole("dialog").getByRole("button", { name: "Start" }).click();
    await expect(page.getByText("Work started.").first()).toBeVisible();
    expect((await (await request.get(`/api/assets/${asset.id}`)).json()).status).toBe("InMaintenance");

    // completing is refused until every step is ticked
    await page.getByRole("button", { name: "Complete" }).first().click();
    await page.getByRole("dialog", { name: "Complete work" }).getByLabel("What was done?").fill("Replaced the spark plug");
    await page.getByRole("dialog", { name: "Complete work" }).getByRole("button", { name: "Complete" }).click();
    await expect(page.getByRole("dialog", { name: "Complete work" }).getByRole("alert")).toContainText("checklist step");
    await page.getByRole("dialog", { name: "Complete work" }).getByRole("button", { name: "Cancel" }).click();

    // A slow save of the second tick (a busy server) must not be undone by the reload that follows the first tick.
    let puts = 0;
    await page.route(/\/checklist$/, async (route) => { if (route.request().method() === "PUT" && ++puts === 2) await new Promise((r) => setTimeout(r, 2500)); await route.continue(); });
    await page.route(/\/api\/work-orders\/[0-9a-f-]{36}$/, async (route) => {
      if (route.request().method() !== "GET") return route.continue();
      const res = await route.fetch(); await new Promise((r) => setTimeout(r, 800)); await route.fulfill({ response: res }); // answered now, delivered late
    });
    await page.getByRole("checkbox", { name: "Check fuel" }).check();
    const reload = page.waitForResponse((r) => /\/api\/work-orders\/[0-9a-f-]{36}$/.test(r.url()) && r.request().method() === "GET");
    await page.waitForResponse((r) => r.url().endsWith("/checklist") && r.request().method() === "PUT"); // the first tick is saved and the page reloads the order
    await page.getByRole("checkbox", { name: "Replace spark plug" }).click(); // its save is held back
    await reload; await page.waitForTimeout(300); // the reload from the first tick has landed while the second is still saving
    expect(await page.getByRole("checkbox", { name: "Replace spark plug" }).isChecked()).toBe(true);
    await expect(page.getByRole("checkbox", { name: "Check fuel" })).toBeChecked();
    await page.waitForResponse((r) => r.url().endsWith("/checklist") && r.request().method() === "PUT");
    await expect(page.getByRole("checkbox", { name: "Replace spark plug" })).toBeChecked();
    await page.unrouteAll({ behavior: "wait" }); // let the held-back answers finish before the rest of the flow
    await page.getByRole("button", { name: "Add cost" }).click();
    const cost = page.getByRole("dialog", { name: "Add cost" });
    await cost.getByLabel("Amount (IDR)").fill("150000");
    await cost.locator("#ac-desc").fill("Spark plug");
    await cost.getByLabel("Hours (optional)").fill("1.5");
    await cost.getByRole("button", { name: "Add" }).click();
    await expect(page.getByText("Cost added.").first()).toBeVisible();
    await expect(page.getByRole("table", { name: "Costs" })).toContainText("Spark plug");

    await page.getByRole("button", { name: "Complete" }).first().click();
    const done = page.getByRole("dialog", { name: "Complete work" });
    await done.getByLabel("What was done?").fill("Replaced the spark plug and checked fuel");
    await done.getByRole("button", { name: "Complete" }).click();
    await expect(page.getByText("Work completed.").first()).toBeVisible();
    expect((await (await request.get(`/api/assets/${asset.id}`)).json()).status).toBe("InStock");

    await page.getByRole("button", { name: "Close" }).first().click();
    await page.getByRole("dialog").getByRole("button", { name: "Close", exact: true }).last().click();
    await expect(page.getByText("Work order closed.").first()).toBeVisible();
  });

  test("a schedule raises a preventive order on demand", async ({ page, request }) => {
    const cat = await apiPost(request, "/api/asset-categories", { name: `Sch Cat ${stamp}`, codePrefix: `H${stamp.slice(-4)}` });
    const made = await apiPost(request, "/api/assets", { name: `Boiler ${stamp}`, categoryId: (await cat.json()).id, status: "InStock" });
    expect(made.status()).toBe(201);
    const soon = new Date(Date.now() + 3 * 864e5).toISOString().slice(0, 10);

    await page.goto("/maintenance/schedules");
    await page.getByRole("button", { name: "New schedule" }).first().click();
    const dlg = page.getByRole("dialog", { name: "New schedule" });
    await dlg.getByLabel("Find the asset").fill(`Boiler ${stamp}`);
    await expect(dlg.locator("#wo-asset option:not([disabled])")).toHaveCount(1);
    await dlg.locator("#wo-asset").selectOption({ index: 1 });
    await dlg.getByLabel("Job").fill(`Annual boiler service ${stamp}`);
    await dlg.getByLabel("Repeat every (days)").fill("365");
    await dlg.getByLabel("First due date").fill(soon);
    await dlg.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Schedule saved.").first()).toBeVisible();
    const generated = page.waitForResponse((r) => r.url().includes("/api/maintenance-schedules/generate") && r.ok());
    await page.getByRole("button", { name: "Raise due work now" }).click();
    await generated;

    await page.goto("/maintenance");
    await page.getByLabel("Search work orders").fill(`Annual boiler service ${stamp}`);
    await expect(page.getByRole("link", { name: `Annual boiler service ${stamp}` })).toBeVisible();
    await expect(page.getByRole("table", { name: "Work orders" })).toContainText("Preventive");
  });
});

test("a plain user cannot reach maintenance", async ({ browser }) => {
  const ctx = await browser.newContext({ storageState: authFile("member") }); const p = await ctx.newPage();
  await p.goto("/maintenance");
  await expect(p.getByText("Access denied")).toBeVisible();
  expect((await ctx.request.get("/api/work-orders")).status()).toBe(403);
  await ctx.close();
});
