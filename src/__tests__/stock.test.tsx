import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { LowBadge, MovementBadge, qtyText } from "@/components/assets/stock";
import { setLang } from "@/i18n";

afterEach(() => setLang("en", false));

describe("stock helpers", () => {
  it("shows quantities with their unit and at most two decimals", () => {
    expect(qtyText(12, "pcs")).toBe("12 pcs");
    expect(qtyText(2.5, "liter")).toMatch(/^2[.,]5 liter$/);
    expect(qtyText(-3)).toBe("-3");
  });

  it("names movements and the low state in both languages", () => {
    const { rerender } = render(<MovementBadge kind="Adjustment" />);
    expect(screen.getByText("Count correction")).toHaveClass("pill", "orange");
    setLang("id", false);
    rerender(<MovementBadge kind="Issue" />);
    expect(screen.getByText("Diserahkan")).toBeInTheDocument();
    rerender(<LowBadge low />);
    expect(screen.getByText("Stok menipis")).toHaveClass("pill", "red");
    rerender(<LowBadge low={false} />);
    expect(screen.getByText("Cukup")).toHaveClass("pill", "green");
  });
});
