"use client";

import { FileButton } from "@/components/ui/file-button";
import { useEffect, useRef, useState } from "react";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { post } from "@/lib/api/client";
import type { AssetImportResult } from "@/lib/api/types";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const TEMPLATE = "name,category,serial_no,status,location,cost_center,acquisition_date,acquisition_cost,currency,warranty_until,notes\nLaptop Dell Latitude,IT,SN-0001,In use,HQ,CC-IT,2026-01-15,15000000,IDR,2029-01-15,\n";
const MAX_BYTES = 500_000;

/** AST-009 — bulk-register assets from a CSV. Always checks the file first (nothing is written), then imports on a second, explicit click. */
export function ImportAssetsDrawer({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const fileRef = useRef<HTMLInputElement>(null);
  const [csv, setCsv] = useState(""); const [fileName, setFileName] = useState("");
  const [check, setCheck] = useState<AssetImportResult | null>(null); const [done, setDone] = useState<AssetImportResult | null>(null);
  const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setCsv(""); setFileName(""); setCheck(null); setDone(null); setErr(""); } }, [open]);

  async function pick(e: React.ChangeEvent<HTMLInputElement>) {
    const f = e.target.files?.[0]; setCheck(null); setDone(null); setErr("");
    if (!f) return;
    if (f.size > MAX_BYTES) { setErr(t("The file is larger than 500 KB.")); return; }
    setCsv(await f.text()); setFileName(f.name);
  }
  async function send(dryRun: boolean) {
    setErr(""); if (!csv) { setErr(t("Choose a CSV file first.")); return; }
    setBusy(true);
    const r = await run(() => post<AssetImportResult>("/api/assets/import", { csv, dryRun }), undefined, { silent: true });
    setBusy(false);
    if (!r.ok) { setErr(r.error); return; }
    if (dryRun) setCheck(r.data); else { setDone(r.data); onDone(); }
  }
  const shown = done ?? check; const okRows = check ? check.total - check.failed : 0;
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Import assets")} description={t("Register many assets at once from a CSV file. Nothing is saved until you confirm.")}
      footer={done ? <Button variant="primary" onClick={onClose}>{t("Close")}</Button> : <><Button onClick={onClose}>{t("Cancel")}</Button>
        {!check ? <Button variant="primary" disabled={busy || !csv} onClick={() => send(true)}>{busy ? t("Checking…") : t("Check file")}</Button>
          : <Button variant="primary" disabled={busy || okRows === 0} onClick={() => send(false)}>{busy ? t("Importing…") : t("Import {n} assets", { n: okRows })}</Button>}</>}>
      <div className="stack">
        {err && <div className="form-alert err" role="alert">{err}</div>}
        {!done && (
          <div>
            <label htmlFor="imp-asset-file" className="fl-label">{t("CSV file")}</label>
            <div><FileButton id="imp-asset-file" ref={fileRef} accept=".csv,text/csv" onChange={pick} /></div>
            <p className="field-help">{t("Columns:")} <code>name</code>, <code>category</code> {t("(required);")} <code>serial_no</code>, <code>status</code>, <code>location</code>, <code>cost_center</code>, <code>acquisition_date</code>, <code>acquisition_cost</code>, <code>currency</code>, <code>warranty_until</code>, <code>notes</code> {t("(optional). Up to 500 rows.")} {fileName && <b>{fileName}</b>}{" "}
              <a href={`data:text/csv;charset=utf-8,${encodeURIComponent(TEMPLATE)}`} download="assets-template.csv">{t("Download a template")}</a></p>
          </div>
        )}
        {shown && <>
          <div className={`form-alert ${shown.failed ? "warn" : "ok"}`} role="status">
            {done ? t("{created} registered, {failed} skipped.", { created: done.created, failed: done.failed })
              : t("{ok} of {total} rows are ready{skipped}.", { ok: okRows, total: shown.total, skipped: shown.failed ? `; ${shown.failed} ${t("will be skipped")}` : "" })}
          </div>
          {shown.rows.some((r) => r.status === "error") && (
            <table className="tbl" aria-label={t("Rows with problems")}><thead><tr><th>{t("Line")}</th><th>{t("Name")}</th><th>{t("Problem")}</th></tr></thead>
              <tbody>{shown.rows.filter((r) => r.status === "error").map((r) => <tr key={r.line}><td>{r.line}</td><td>{r.name || "—"}</td><td>{r.message}</td></tr>)}</tbody></table>
          )}
        </>}
      </div>
    </Overlay>
  );
}
