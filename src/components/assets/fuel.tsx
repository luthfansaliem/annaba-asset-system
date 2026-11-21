"use client";

import { useEffect, useRef, useState } from "react";
import { Fuel, Plus, Receipt } from "lucide-react";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { Field, TextInput } from "@/components/ui/field";
import { Panel } from "@/components/ui/card";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { api, get, post } from "@/lib/api/client";
import type { FuelItem, FuelLog } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { formatLocale, t } from "@/i18n";
import { useRun } from "@/lib/use-run";
import { meterText } from "./vehicle";

const num = (n: number, digits = 1) => new Intl.NumberFormat(formatLocale(), { maximumFractionDigits: digits }).format(n);
export const litresText = (n: number) => t("{n} L", { n: num(n, 2) });
export const kmPerLitreText = (n: number | null | undefined) => (n === null || n === undefined ? "—" : t("{n} km/L", { n: num(n, 2) }));
const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(formatLocale(), { style: "currency", currency: cur, maximumFractionDigits: 0 }).format(n); } catch { return `${cur} ${n}`; } };
export const fuelMoney = money;
/** "309.400" or "309,400" are thousands (Rupiah has no cents in practice); "309.40" / "309,4" are decimals. */
export const parseMoney = (s: string) => { const v = s.replace(/\s/g, ""); return /^\d{1,3}([.,]\d{3})+$/.test(v) ? Number(v.replace(/[.,]/g, "")) : Number(v.replace(",", ".")); };

// ───────── fuel (BBM) ─────────

/** A vehicle's fuel log: fills with km/L, the totals (costs only for people who may see them), and the buttons to log a fill, add a receipt or void one. */
export function FuelPanel({ assetId, refreshKey, hideWhenEmpty, onChanged }: { assetId: string; refreshKey?: number; hideWhenEmpty?: boolean; onChanged?: () => void }) {
  const run = useRun(); const [tick, setTick] = useState(0); const [open, setOpen] = useState(false); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const q = useQuery(() => get<FuelLog>(`/api/assets/${assetId}/fuel`), [assetId, refreshKey, tick]);
  const file = useRef<HTMLInputElement>(null); const [receiptFor, setReceiptFor] = useState<FuelItem | null>(null); const [upErr, setUpErr] = useState("");
  const done = () => { setTick((n) => n + 1); onChanged?.(); };
  const log = q.data;
  if (hideWhenEmpty && log && !log.canAdd && log.entries.length === 0) return null;
  const voidIt = (f: FuelItem) => setConfirm({
    title: t("Void this fill?"), danger: true, confirmLabel: t("Void"), reasonLabel: t("Reason (required)"), reasonMin: 3,
    body: <>{fmtDate(f.filledOn)} · {litresText(f.litres)} · {meterText(f.odometerKm, "Km")}<br />{t("It stays on the record, marked void, and drops out of the totals.")}</>,
    onConfirm: async (reason) => { if ((await run(() => post(`/api/fuel/${f.id}/void`, { reason: reason ?? "" }), t("Fill voided."))).ok) done(); },
  });
  async function pick(e: React.ChangeEvent<HTMLInputElement>) {
    const f = e.target.files?.[0]; e.target.value = ""; setUpErr("");
    if (!f || !receiptFor) return;
    if (f.size > 10 * 1024 * 1024) { setUpErr(t("The file is too large ({max} MB at most).", { max: 10 })); return; }
    const r = await run(() => api<FuelItem>(`/api/fuel/${receiptFor.id}/receipt`, { method: "POST", rawBody: f, contentType: f.type || "application/octet-stream", query: { name: f.name } }), t("Receipt added."), { silent: true });
    setReceiptFor(null);
    if (!r.ok) { setUpErr(t(r.fields?.file ?? r.error)); return; }
    done();
  }
  return (
    <Panel title={t("Fuel (BBM)")} description={t("Every fill with the odometer at the pump. Km per litre compares each fill with the one before (full tank each time).")}
      actions={log?.canAdd ? <Button size="sm" variant="primary" onClick={() => setOpen(true)}><Fuel size={14} /> {t("Log a fill")}</Button> : undefined}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !log ? <SkeletonRows rows={2} /> : (
        <>
          <div className="row" style={{ gap: 24, marginBottom: 12 }}>
            <div><small className="muted">{t("Km per litre")}</small><div><b style={{ fontSize: 20 }}>{kmPerLitreText(log.kmPerLitre)}</b></div></div>
            <div><small className="muted">{t("Litres")}</small><div><b style={{ fontSize: 20 }}>{litresText(log.totalLitres)}</b></div></div>
            {log.kmDriven !== null && <div><small className="muted">{t("Km between fills")}</small><div><b style={{ fontSize: 20 }}>{meterText(log.kmDriven, "Km")}</b></div></div>}
            {log.totals?.map((c) => <div key={c.currency}><small className="muted">{t("Fuel cost")}</small><div><b style={{ fontSize: 20 }}>{money(c.total, c.currency)}</b></div></div>)}
          </div>
          {upErr && <div className="form-alert err" role="alert">{upErr}</div>}
          {log.entries.length === 0 ? <p className="muted">{t("No fills logged yet.")}</p> : (
            <div className="tbl-wrap"><table className="tbl" aria-label={t("Fuel fills")}>
              <thead><tr><th>{t("Date")}</th><th>{t("Litres")}</th>{log.canSeeCost && <th>{t("Amount")}</th>}<th>{t("Odometer")}</th><th className="hide-sm">{t("Km/L")}</th><th className="hide-md">{t("Station")}</th><th className="hide-md">{t("By")}</th><th /></tr></thead>
              <tbody>{log.entries.map((f) => (
                <tr key={f.id} style={f.voided ? { opacity: 0.55 } : undefined}>
                  <td>{fmtDate(f.filledOn)}{f.voided && <small className="sub">{t("Void")}: {f.voidReason}</small>}</td>
                  <td>{litresText(f.litres)}</td>
                  {log.canSeeCost && <td>{f.amount !== undefined ? money(f.amount, f.currency) : "—"}</td>}
                  <td>{meterText(f.odometerKm, "Km")}{f.kmSinceLast !== null && <small className="sub">+{meterText(f.kmSinceLast, "Km")}</small>}</td>
                  <td className="hide-sm">{f.voided ? "—" : kmPerLitreText(f.kmPerLitre)}</td>
                  <td className="hide-md">{f.station ?? "—"}{f.note && <small className="sub">{f.note}</small>}</td>
                  <td className="hide-md">{f.byName ?? "—"}</td>
                  <td><span className="row" style={{ gap: 6, flexWrap: "nowrap" }}>
                    {f.hasReceipt ? <a className="btn sm" href={`/api/fuel/${f.id}/receipt`} target="_blank" rel="noreferrer"><Receipt size={13} /> {t("Fuel receipt")}</a>
                      : !f.voided && log.canAdd ? <Button size="sm" onClick={() => { setReceiptFor(f); setUpErr(""); file.current?.click(); }}><Plus size={13} /> {t("Fuel receipt")}</Button> : null}
                    {log.canVoid && !f.voided && <Button size="sm" variant="danger-outline" onClick={() => voidIt(f)}>{t("Void")}</Button>}
                  </span></td>
                </tr>
              ))}</tbody>
            </table></div>
          )}
          <input ref={file} type="file" accept=".png,.jpg,.jpeg,.webp,.pdf" onChange={pick} style={{ display: "none" }} aria-label={t("Choose the receipt")} />
        </>
      )}
      <FuelDrawer open={open} assetId={assetId} onClose={() => setOpen(false)} onDone={done} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Panel>
  );
}

/** Log one fill. Used on the asset page and from My Assets by whoever holds the vehicle. */
export function FuelDrawer({ open, assetId, label, onClose, onDone }: { open: boolean; assetId: string; label?: string; onClose: () => void; onDone: () => void }) {
  const run = useRun();
  const today = () => { const d = new Date(); const p = (n: number) => String(n).padStart(2, "0"); return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`; };
  const [on, setOn] = useState(""); const [litres, setLitres] = useState(""); const [amount, setAmount] = useState(""); const [currency, setCurrency] = useState("IDR"); const [km, setKm] = useState("");
  const [station, setStation] = useState(""); const [note, setNote] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setOn(today()); setLitres(""); setAmount(""); setCurrency("IDR"); setKm(""); setStation(""); setNote(""); setErr({}); setForm(""); } }, [open]);
  const dec = (s: string) => Number(s.replace(/\s/g, "").replace(",", "."));
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (!on) n.filledOn = t("Choose the date of the fill.");
    if (!(dec(litres) > 0)) n.litres = t("Enter the litres: more than 0, at most 2,000.");
    if (!amount.trim() || !(parseMoney(amount) >= 0)) n.amount = t("Enter what it cost (zero or more).");
    if (!km.trim() || !(dec(km) >= 0)) n.odometerKm = t("Enter the odometer (km) at the pump.");
    setErr(n); if (Object.keys(n).length) return;
    setBusy(true);
    const r = await run(() => post<FuelItem>(`/api/assets/${assetId}/fuel`, {
      filledOn: on, litres: dec(litres), amount: parseMoney(amount), currency: currency.trim().toUpperCase() || "IDR", odometerKm: dec(km), station: station.trim() || null, note: note.trim() || null,
    }), t("Fill logged."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {};
    setErr({ filledOn: fe.filledOn ?? "", litres: fe.litres ?? "", amount: fe.amount ?? "", currency: fe.currency ?? "", odometerKm: fe.odometerKm ?? "", station: fe.station ?? "", note: fe.note ?? "" });
    if (!Object.values(fe).some(Boolean)) setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Log a fill")} description={label ?? t("Fill the tank, then note the litres, the price and the odometer. You can add a photo of the receipt afterwards.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="fuel-form" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></>}>
      <form id="fuel-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <div className="fgrid">
          <Field label={t("Date")} htmlFor="fu-on" required error={err.filledOn}><TextInput id="fu-on" type="date" value={on} invalid={!!err.filledOn} onChange={(e) => setOn(e.target.value)} /></Field>
          <Field label={t("Odometer (km)")} htmlFor="fu-km" required error={err.odometerKm}><TextInput id="fu-km" data-autofocus inputMode="decimal" autoComplete="off" value={km} invalid={!!err.odometerKm} onChange={(e) => setKm(e.target.value)} /></Field>
          <Field label={t("Litres")} htmlFor="fu-l" required error={err.litres}><TextInput id="fu-l" inputMode="decimal" autoComplete="off" value={litres} invalid={!!err.litres} onChange={(e) => setLitres(e.target.value)} placeholder="40" /></Field>
          <Field label={t("Amount paid")} htmlFor="fu-amt" required error={err.amount || err.currency}>
            <div className="row" style={{ gap: 6, flexWrap: "nowrap" }}>
              <TextInput id="fu-amt" inputMode="decimal" autoComplete="off" value={amount} invalid={!!err.amount} onChange={(e) => setAmount(e.target.value)} placeholder="400000" />
              <div style={{ width: 80 }}><TextInput aria-label={t("Currency")} value={currency} maxLength={3} invalid={!!err.currency} onChange={(e) => setCurrency(e.target.value)} /></div>
            </div>
          </Field>
        </div>
        <Field label={t("Fuel station")} htmlFor="fu-st" error={err.station}><TextInput id="fu-st" value={station} maxLength={120} invalid={!!err.station} onChange={(e) => setStation(e.target.value)} placeholder={t("e.g. SPBU 64.751.01")} /></Field>
        <Field label={t("Note (optional)")} htmlFor="fu-note" error={err.note}><TextInput id="fu-note" value={note} maxLength={500} invalid={!!err.note} onChange={(e) => setNote(e.target.value)} /></Field>
        <p className="field-help">{t("A fill logged today above the current odometer also updates the vehicle's meter, so services by km stay on time.")}</p>
      </form>
    </Overlay>
  );
}
