import { describe, expect, it } from "vitest";
import { activeTrail, isGroup, leaves, nav, visibleNav } from "@/config/nav";

describe("sidebar menu", () => {
  it("opens the group of the most specific item, wherever it sits in the menu", () => {
    expect(activeTrail(nav, "/assets")).toEqual(["Assets"]);
    expect(activeTrail(nav, "/assets/0198-some-asset-id")).toEqual(["Assets"]);
    expect(activeTrail(nav, "/assets/fuel")).toEqual(["Vehicles"]); // not Assets, although it starts with /assets
    expect(activeTrail(nav, "/assets/renewals")).toEqual(["Vehicles"]);
    expect(activeTrail(nav, "/assets/categories")).toEqual(["Master Data"]);
    expect(activeTrail(nav, "/stock/0198-item")).toEqual([]); // a top-level item: no group to open
    expect(activeTrail(nav, "/users/all")).toEqual(["Identity & Access", "Users"]);
    expect(activeTrail(nav, "/nowhere")).toBeNull();
  });

  it("keeps the asset group short and every page reachable exactly once", () => {
    const assets = nav.find((n) => isGroup(n) && n.title === "Assets");
    expect(assets && isGroup(assets) ? assets.children.length : 0).toBeLessThanOrEqual(5);
    const hrefs = leaves(nav).map((l) => l.href);
    expect(new Set(hrefs).size).toBe(hrefs.length);
    for (const h of ["/assets", "/assets/stocktakes", "/assets/renewals", "/assets/fuel", "/stock", "/reports", "/assets/categories", "/assets/models", "/assets/vendors", "/assets/locations", "/assets/cost-centers"]) expect(hrefs).toContain(h);
  });

  it("an employee sees none of the asset, vehicle, stock or master data menus", () => {
    const titles = visibleNav(nav, () => false).map((n) => (isGroup(n) ? n.title : n.label));
    expect(titles).not.toContain("Assets"); expect(titles).not.toContain("Vehicles"); expect(titles).not.toContain("Stock"); expect(titles).not.toContain("Master Data");
    expect(titles).toContain("Personal");
  });
});
