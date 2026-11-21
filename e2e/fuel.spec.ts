import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = Date.now().toString(36).toUpperCase();
const PDF = Buffer.from("%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[]/Count 0>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n");

test.describe("fuel (BBM)", () => {
  test.use({ storageState: authFile("admin") });

  test("log a fill, add its receipt (a fake one is refused), void it with a reason and the totals follow", async ({ page, request }) => {
    const cat = await apiPost(request, "/api/asset-categories", { name: `Fuel Cat ${stamp}`, codePrefix: `F${stamp.slice(-4)}` });
    expect(cat.status()).toBe(201);
    const asset = await (await apiPost(request, "/api/assets", { name: `Avanza ${stamp}`, categoryId: (await cat.json()).id, status: "InStock" })).json() as { id: string };
    expect((await apiPost(request, `/api/assets/${asset.id}/meter`, { value: 10000, unit: "Km" })).ok()).toBeTruthy();

    await page.goto(`/assets/${asset.id}`);
    await page.getByRole("tab", { name: "Meter & documents" }).click();
    const totalLitres = page.locator('xpath=//small[normalize-space()="Litres"]/following-sibling::div[1]'); // the panel's total, above the table

    // two fills, so the second has km per litre
    for (const [km, litres, amount] of [["10100", "30", "300000"], ["10400", "25", "250000"]]) {
      await page.getByRole("button", { name: "Log a fill" }).click();
      const dlg = page.getByRole("dialog", { name: "Log a fill" });
      await dlg.getByLabel("Odometer (km)").fill(km);
      await dlg.getByLabel("Litres").fill(litres);
      await dlg.getByLabel("Amount paid").fill(amount);
      await dlg.getByRole("button", { name: "Save" }).click();
      await expect(page.getByText("Fill logged.").first()).toBeVisible();
      await expect(dlg).toBeHidden();
    }
    const fills = page.getByRole("table", { name: "Fuel fills" });
    await expect(fills.getByRole("row")).toHaveCount(3); // header + 2
    await expect(totalLitres).toHaveText("55 L");
    await expect(fills.getByRole("row").nth(1)).toContainText("12"); // 300 km / 25 L = 12 km/L on the newest fill

    // a text file named .pdf is refused and says why; a real PDF goes on and can be opened again
    const newest = fills.getByRole("row").nth(1);
    let chooser = page.waitForEvent("filechooser");
    await newest.getByRole("button", { name: "Fuel receipt" }).click();
    await (await chooser).setFiles({ name: "fake.pdf", mimeType: "application/pdf", buffer: Buffer.from("not a pdf at all") });
    await expect(page.getByRole("alert").filter({ hasText: "The file's contents don't match its type." })).toBeVisible();
    await expect(newest.getByRole("button", { name: "Fuel receipt" })).toBeVisible();

    chooser = page.waitForEvent("filechooser");
    await newest.getByRole("button", { name: "Fuel receipt" }).click();
    await (await chooser).setFiles({ name: "struk.pdf", mimeType: "application/pdf", buffer: PDF });
    await expect(page.getByText("Receipt added.").first()).toBeVisible();
    const link = newest.getByRole("link", { name: "Fuel receipt" });
    await expect(link).toBeVisible();
    const got = await request.get((await link.getAttribute("href"))!);
    expect(got.status()).toBe(200); expect(got.headers()["content-type"]).toContain("application/pdf");
    expect(Buffer.from(await got.body()).equals(PDF)).toBe(true);

    // voiding needs a reason: without one the dialog stays open and says so
    await newest.getByRole("button", { name: "Void" }).click();
    const confirm = page.getByRole("dialog", { name: "Void this fill?" });
    await expect(confirm.getByRole("textbox")).not.toHaveAttribute("placeholder", "Optional");
    await confirm.getByRole("button", { name: "Void" }).click();
    await expect(confirm.getByRole("alert")).toHaveText("Say why (at least 3 characters).");
    await expect(confirm).toBeVisible();
    await confirm.getByRole("textbox").fill("Odometer typed wrong");
    await confirm.getByRole("button", { name: "Void" }).click();
    await expect(page.getByText("Fill voided.").first()).toBeVisible();

    // the void stays on the record with its reason, loses its buttons, and drops out of the totals
    await expect(newest).toContainText("Void: Odometer typed wrong");
    await expect(newest.getByRole("button", { name: "Void" })).toHaveCount(0);
    await expect(totalLitres).toHaveText("30 L");
    const log = await (await request.get(`/api/assets/${asset.id}/fuel`)).json() as { totalLitres: number; entries: { voided: boolean; voidReason: string | null }[] };
    expect(log.totalLitres).toBe(30);
    expect(log.entries.filter((e) => e.voided).map((e) => e.voidReason)).toEqual(["Odometer typed wrong"]);
  });
});
