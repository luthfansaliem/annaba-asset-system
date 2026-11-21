import { afterEach, describe, expect, it } from "vitest";
import { reportCell } from "@/lib/format";
import { setLang } from "@/i18n";

afterEach(() => setLang("en", false));

describe("report cells", () => {
  it("groups numbers in number columns, at most two decimals, in the user's language", () => {
    setLang("id", false);
    expect(reportCell("amount", "1855000.00")).toBe("1.855.000");
    expect(reportCell("km_driven", "1689.0")).toBe("1.689");
    expect(reportCell("cost_per_km", "1098.2847")).toBe("1.098,28");
    expect(reportCell("qty", "-3")).toBe("-3");
    setLang("en", false);
    expect(reportCell("km_per_litre", "10.79")).toBe("10.79");
    expect(reportCell("value", "2720000")).toBe("2,720,000");
  });

  it("translates yes/no flags", () => {
    setLang("id", false);
    expect(reportCell("low", "yes")).toBe("Ya");
    expect(reportCell("low", "no")).toBe("Tidak");
  });

  it("leaves text, codes and empty cells alone", () => {
    expect(reportCell("number", "123456789")).toBe("123456789"); // a document number is not a quantity
    expect(reportCell("tag", "VEH-2026-000001")).toBe("VEH-2026-000001");
    expect(reportCell("currency", "IDR")).toBe("IDR");
    expect(reportCell("amount", null)).toBe("—");
    expect(reportCell("amount", "")).toBe("—");
  });
});
