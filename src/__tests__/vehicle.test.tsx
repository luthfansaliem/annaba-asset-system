import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { RenewalStateBadge, meterText, renewalLabel } from "@/components/assets/vehicle";
import { setLang } from "@/i18n";

afterEach(() => setLang("en", false));

describe("vehicle helpers", () => {
  it("shows a meter reading with its unit, in both languages", () => {
    expect(meterText(null, "Km")).toBe("—");
    expect(meterText(12650.5, "Km")).toMatch(/^12.650[.,]5 km$/);
    expect(meterText(250, "Hours")).toBe("250 hours");
    setLang("id", false);
    expect(meterText(250, "Hours")).toBe("250 jam");
  });

  it("names a document by its kind, or by the name given to it", () => {
    expect(renewalLabel("Inspection")).toBe("Roadworthiness test (KIR)");
    expect(renewalLabel("Other", "Izin operasi genset")).toBe("Izin operasi genset");
    setLang("id", false);
    expect(renewalLabel("Registration")).toBe("STNK");
    expect(renewalLabel("RoadTax")).toBe("Pajak kendaraan tahunan");
  });

  it("says how a document stands and how long is left", () => {
    const { rerender } = render(<RenewalStateBadge item={{ state: "Expired", daysLeft: -3 }} />);
    expect(screen.getByText("Expired")).toHaveClass("pill", "red"); expect(screen.getByText("3 days ago")).toBeInTheDocument();
    rerender(<RenewalStateBadge item={{ state: "DueSoon", daysLeft: 12 }} />);
    expect(screen.getByText("Renew soon")).toHaveClass("pill", "orange"); expect(screen.getByText("in 12 days")).toBeInTheDocument();
    rerender(<RenewalStateBadge item={{ state: "Ok", daysLeft: 0 }} />);
    expect(screen.getByText("Valid")).toHaveClass("pill", "green"); expect(screen.getByText("today")).toBeInTheDocument();
  });
});
