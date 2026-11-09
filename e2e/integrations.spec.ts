import { expect, request as pwRequest, test } from "@playwright/test";
import { apiPost, authFile, reauthIfAsked, WEB } from "./helpers";

const stamp = (process.env.E2E_INTEGRATION_STAMP ??= Date.now().toString(36).toUpperCase());

test.describe("integrations", () => {
  test.use({ storageState: authFile("admin") });

  test("create a read-only API key, use it once, revoke it; add a webhook, test it and remove it", async ({ page, request }) => {
    const cat = await (await apiPost(request, "/api/asset-categories", { name: `Int Cat ${stamp}`, codePrefix: `I${stamp.slice(-4)}` })).json() as { id: string };
    expect((await apiPost(request, "/api/assets", { name: `Integrated item ${stamp}`, categoryId: cat.id, status: "InStock", acquisitionCost: 4_000_000 })).status()).toBe(201);

    await page.goto("/admin/integrations");
    await expect(page.getByRole("heading", { name: "Integrations", level: 1 })).toBeVisible();

    // ── API key ──
    await page.getByRole("button", { name: "New API key" }).click();
    const dlg = page.getByRole("dialog", { name: "New API key" });
    await dlg.getByLabel("Name").fill(`BI tool ${stamp}`);
    await dlg.getByRole("button", { name: "Create key" }).click();
    await reauthIfAsked(page);
    const once = page.getByRole("dialog", { name: "Your new API key" });
    const token = await once.getByLabel("API key").inputValue();
    expect(token).toMatch(/^aak_/);
    await once.getByRole("button", { name: "I have copied it" }).click();
    const row = page.getByRole("table", { name: "API keys" }).getByRole("row", { name: new RegExp(`BI tool ${stamp}`) });
    await expect(row).toContainText("Active"); await expect(row).not.toContainText(token);

    // another system uses it: it reads assets, sees no cost, and cannot write
    const ext = await pwRequest.newContext({ baseURL: WEB, extraHTTPHeaders: { Authorization: `Bearer ${token}` } });
    const list = await ext.get(`/api/integration/v1/assets?q=${encodeURIComponent(`Integrated item ${stamp}`)}`);
    expect(list.status()).toBe(200); const body = await list.json();
    expect(body.total).toBe(1); expect(JSON.stringify(body)).not.toContain("4000000");
    expect((await ext.post("/api/integration/v1/assets", { data: {} })).status()).toBe(405);
    expect((await (await pwRequest.newContext({ baseURL: WEB })).get("/api/integration/v1/assets")).status()).toBe(401);

    await row.getByRole("button", { name: /^Revoke/ }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Revoke", exact: true }).last().click();
    await expect(page.getByText("Key revoked.").first()).toBeVisible();
    expect((await ext.get("/api/integration/v1/assets")).status()).toBe(401);
    await ext.dispose();

    // ── webhook ──
    await page.getByRole("button", { name: "New webhook" }).click();
    const wh = page.getByRole("dialog", { name: "New webhook" });
    await wh.getByLabel("Name").fill(`ERP ${stamp}`);
    await wh.getByLabel("Address").fill("http://insecure.example.com/hook");
    await wh.getByRole("button", { name: "Save" }).click();
    await expect(wh.getByText("The address must start with https://.")).toBeVisible();
    await wh.getByLabel("Address").fill("https://hooks.invalid/assets");
    await wh.getByRole("button", { name: "Save" }).click();
    await reauthIfAsked(page);
    const secret = page.getByRole("dialog", { name: "Signing secret" });
    expect(await secret.getByLabel("Signing secret").inputValue()).toMatch(/^whsec_/);
    await secret.getByRole("button", { name: "I have copied it" }).click();
    const hook = page.getByRole("table", { name: "Webhooks" }).getByRole("row", { name: new RegExp(`ERP ${stamp}`) });
    await expect(hook).toContainText("Active");

    await hook.getByRole("button", { name: "Send test" }).click();
    await expect(page.getByText(/Test event queued/).first()).toBeVisible();
    await hook.getByRole("button", { name: "Deliveries" }).click();
    await expect(page.getByRole("dialog", { name: "Recent deliveries" }).getByText("ping")).toBeVisible();
    await page.getByRole("dialog", { name: "Recent deliveries" }).getByRole("button", { name: "Close", exact: true }).last().click();

    await hook.getByRole("button", { name: /^Remove/ }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Remove", exact: true }).last().click();
    await expect(page.getByText("Webhook removed.").first()).toBeVisible();
  });

  test("a plain user cannot reach integrations", async ({ browser }) => {
    const ctx = await browser.newContext({ storageState: authFile("member") }); const p = await ctx.newPage();
    await p.goto("/admin/integrations");
    await expect(p.getByText("Access denied")).toBeVisible();
    expect((await ctx.request.get("/api/api-keys")).status()).toBe(403);
    expect((await ctx.request.get("/api/webhooks")).status()).toBe(403);
    await ctx.close();
  });
});
