import { afterEach, describe, expect, it } from "vitest";
import { kmPerLitreText, litresText, parseMoney } from "@/components/assets/fuel";
import { setLang } from "@/i18n";

afterEach(() => setLang("en", false));

describe("fuel helpers", () => {
  it("shows litres and km per litre in the reader's number format", () => {
    expect(kmPerLitreText(null)).toBe("—"); expect(kmPerLitreText(12)).toBe("12 km/L"); expect(litresText(25.5)).toBe("25.5 L");
    setLang("id", false);
    expect(litresText(25.5)).toBe("25,5 L"); expect(kmPerLitreText(10.52)).toBe("10,52 km/L");
  });

  it("reads an amount typed with thousands separators or decimals", () => {
    expect(parseMoney("309.400")).toBe(309400); expect(parseMoney("1.250.000")).toBe(1250000); expect(parseMoney("309,400")).toBe(309400);
    expect(parseMoney("309.40")).toBe(309.4); expect(parseMoney("12,5")).toBe(12.5); expect(parseMoney(" 400000 ")).toBe(400000);
    expect(Number.isNaN(parseMoney("abc"))).toBe(true);
  });
});
