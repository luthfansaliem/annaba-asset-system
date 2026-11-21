"use client";

import { useState } from "react";
import { Overlay } from "./overlay";
import { Button } from "./button";
import { t } from "@/i18n";

/**
 * reasonLabel asks for a reason; reasonMin makes it required (at least that many characters, after trimming) so the dialog stays open and says so
 * instead of sending an empty reason the server will refuse.
 */
export type ConfirmSpec = { title: string; body: React.ReactNode; confirmLabel: string; danger?: boolean; reasonLabel?: string; reasonMin?: number; onConfirm: (reason?: string) => void };

/** Generic confirmation for sensitive operations (optionally asks for a reason). */
export function ConfirmOverlay({ spec, onClose }: { spec: ConfirmSpec | null; onClose: () => void }) {
  const [reason, setReason] = useState(""); const [err, setErr] = useState("");
  const close = () => { setReason(""); setErr(""); onClose(); };
  const required = !!spec?.reasonLabel && (spec.reasonMin ?? 0) > 0;
  const confirm = () => {
    if (required && reason.trim().length < spec!.reasonMin!) { setErr(t("Say why (at least {n} characters).", { n: spec!.reasonMin! })); return; }
    spec?.onConfirm(reason.trim() || undefined); close();
  };
  return (
    <Overlay open={!!spec} onClose={close} title={spec?.title ?? ""}
      footer={<><Button onClick={close}>{t("Cancel")}</Button><Button variant={spec?.danger ? "danger" : "primary"} data-autofocus onClick={confirm}>{spec?.confirmLabel}</Button></>}>
      <div className="confirm-body">{spec?.body}</div>
      {spec?.reasonLabel && (
        <label className="fl" style={{ display: "block", marginTop: 12 }}>
          <span style={{ fontWeight: 700, fontSize: 12 }}>{spec.reasonLabel}</span>
          <div className="ctl" style={{ marginTop: 5 }}>
            <input value={reason} maxLength={500} aria-invalid={!!err || undefined} aria-required={required || undefined}
              onChange={(e) => { setReason(e.target.value); if (err) setErr(""); }} placeholder={required ? undefined : t("Optional")} />
          </div>
          {err && <p className="field-error" role="alert">{err}</p>}
        </label>
      )}
    </Overlay>
  );
}
