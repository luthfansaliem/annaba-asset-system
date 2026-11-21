import { fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { setLang } from "@/i18n";

afterEach(() => setLang("en", false));

const spec = (over: Partial<ConfirmSpec> = {}): ConfirmSpec => ({ title: "Void this fill?", body: "x", confirmLabel: "Void", danger: true, reasonLabel: "Reason (required)", onConfirm: vi.fn(), ...over });

describe("confirm dialog", () => {
  it("keeps a required reason from going out empty and says why, without the 'Optional' hint", () => {
    const s = spec({ reasonMin: 3 }); const onClose = vi.fn();
    render(<ConfirmOverlay spec={s} onClose={onClose} />);
    const input = screen.getByRole("textbox");
    expect(input).not.toHaveAttribute("placeholder");
    fireEvent.change(input, { target: { value: " a " } });
    fireEvent.click(screen.getByRole("button", { name: "Void" }));
    expect(s.onConfirm).not.toHaveBeenCalled(); expect(onClose).not.toHaveBeenCalled();
    expect(screen.getByRole("alert")).toHaveTextContent("Say why (at least 3 characters).");
    fireEvent.change(input, { target: { value: "  Wrong odometer  " } });
    fireEvent.click(screen.getByRole("button", { name: "Void" }));
    expect(s.onConfirm).toHaveBeenCalledWith("Wrong odometer"); expect(onClose).toHaveBeenCalled();
  });

  it("an optional reason still says so and may be left empty", () => {
    setLang("id", false);
    const s = spec({ reasonLabel: "Reason (optional)" });
    render(<ConfirmOverlay spec={s} onClose={() => {}} />);
    expect(screen.getByRole("textbox")).toHaveAttribute("placeholder", "Opsional");
    fireEvent.click(screen.getByRole("button", { name: "Void" }));
    expect(s.onConfirm).toHaveBeenCalledWith(undefined);
  });
});
