import { expect, test } from "@playwright/test";
import { apiPost, authFile } from "./helpers";

const stamp = (process.env.E2E_REQUEST_STAMP ??= Date.now().toString(36).toUpperCase());

test("request equipment → approver approves → custodian hands over → holder reports it damaged → approver approves", async ({ browser }) => {
  const admin = await browser.newContext({ storageState: authFile("admin") }); const member = await browser.newContext({ storageState: authFile("member") });
  const ap = await admin.newPage(); const mp = await member.newPage();

  // a category and one asset in stock, made through the API
  const cat = await apiPost(admin.request, "/api/asset-categories", { name: `Req Cat ${stamp}`, codePrefix: `Q${stamp.slice(-4)}` });
  expect(cat.status()).toBe(201);
  const made = await apiPost(admin.request, "/api/assets", { name: `Tablet ${stamp}`, categoryId: (await cat.json()).id, status: "InStock" });
  expect(made.status()).toBe(201);

  // the plain user asks for it
  await mp.goto("/asset-requests");
  await mp.getByLabel("What do you need?").selectOption({ label: `Req Cat ${stamp}` });
  await mp.getByLabel("Why do you need it?").fill("Field work next week needs a tablet.");
  await mp.getByRole("button", { name: "Send request" }).click();
  await expect(mp.getByText("Request sent. Someone will review it.").first()).toBeVisible();
  await expect(mp.getByRole("table", { name: "My asset requests" }).getByText("Pending").first()).toBeVisible();
  await expect(mp.getByRole("heading", { name: "Review requests" })).toHaveCount(0); // no review queue for a plain user

  // the approver approves it, then hands the tablet over
  await ap.goto("/asset-requests");
  const row = ap.getByRole("table", { name: "Asset requests to review" }).getByRole("row", { name: new RegExp(`Req Cat ${stamp}`) });
  await row.getByRole("button", { name: "Approve" }).click();
  await ap.getByRole("dialog", { name: "Approve request" }).getByRole("button", { name: "Approve" }).click();
  await expect(ap.getByText("Request approved.").first()).toBeVisible();
  await ap.getByRole("button", { name: "To hand over" }).or(ap.getByRole("tab", { name: "To hand over" })).first().click();
  await ap.getByRole("table", { name: "Asset requests to review" }).getByRole("row", { name: new RegExp(`Req Cat ${stamp}`) }).getByRole("button", { name: "Hand over" }).click();
  const dlg = ap.getByRole("dialog", { name: "Hand over an asset" });
  await dlg.getByLabel("Asset in stock").selectOption({ index: 1 });
  await dlg.getByRole("button", { name: "Hand over" }).click();
  await expect(ap.getByText("Asset handed over.").first()).toBeVisible();

  // the holder now sees it and reports it damaged
  await mp.goto("/my-assets");
  const mine = mp.getByRole("table", { name: "My assets" }).getByRole("row", { name: new RegExp(`Tablet ${stamp}`) });
  await expect(mine).toBeVisible();
  await mine.getByRole("button", { name: "Report a problem" }).click();
  const rep = mp.getByRole("dialog", { name: "Report a problem" });
  await rep.getByLabel("Tell us more").fill("The screen cracked when it fell.");
  await rep.getByRole("button", { name: "Send report" }).click();
  await expect(mp.getByText("Report sent. Someone will review it.").first()).toBeVisible();

  // approving the report takes the asset back into maintenance
  await ap.goto("/asset-requests");
  const rrow = ap.getByRole("table", { name: "Asset requests to review" }).getByRole("row", { name: new RegExp(`Tablet ${stamp}`) });
  await rrow.getByRole("button", { name: "Approve" }).click();
  await ap.getByRole("dialog", { name: "Approve request" }).getByRole("button", { name: "Approve" }).click();
  await expect(ap.getByText("Request approved.").first()).toBeVisible();
  await mp.goto("/my-assets");
  await expect(mp.getByRole("table", { name: "My assets" }).getByRole("row", { name: new RegExp(`Tablet ${stamp}`) })).toHaveCount(0);
  const asset = await (await admin.request.get(`/api/assets?q=Tablet ${stamp}`)).json();
  expect(asset.data[0].status).toBe("InMaintenance");

  await admin.close(); await member.close();
});
