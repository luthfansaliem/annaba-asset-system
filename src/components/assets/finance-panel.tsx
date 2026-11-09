"use client";

import { useEffect, useState } from "react";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Overlay } from "@/components/ui/overlay";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get, post, put } from "@/lib/api/client";
import type { AssetDetail, AssetFinance, DepreciationAdjustment, FinancePeriod } from "@/lib/api/types";

export const FISCAL_GROUPS: { key: string; label: string; years: number; building?: boolean }[] = [
  { key: "None", label: "Not set", years: 0 }, { key: "Group1", label: "Group 1 (4 years)", years: 4 }, { key: "Group2", label: "Group 2 (8 years)", years: 8 },
  { key: "Group3", label: "Group 3 (16 years)", years: 16 }, { key: "Group4", label: "Group 4 (20 years)", years: 20 },
  { key: "BuildingPermanent", label: "Permanent building (20 years)", years: 20, building: true }, { key: "BuildingNonPermanent", label: "Non-permanent building (10 years)", years: 10, building: true },
];
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${n}`; } };
const METHOD: Record<string, string> = { None: "Not depreciated", StraightLine: "Straight line", DecliningBalance: "Declining balance" };
function Pairs({ rows }: { rows: [string, React.ReactNode][] }) {
  return <div className="kv wide">{rows.map(([k, v]) => <span key={k} style={{ display: "contents" }}><span>{k}</span><b>{v ?? "—"}</b></span>)}</div>;
}

/**
 * FIN-004 — a closed month can't be edited, so a mistake in it is fixed with a signed correction booked in the current month.
 * Positive adds depreciation, negative takes some back. A reason is required and the correction can't be changed afterwards.
 */
export function AdjustmentDrawer({ open, onClose, onDone, asset }: { open: boolean; onClose: () => void; onDone: () => void; asset: AssetDetail }) {
  const run = useRun(); const [month, setMonth] = useState(""); const [amount, setAmount] = useState(""); const [reason, setReason] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const periods = useQuery(() => (open ? get<FinancePeriod[]>("/api/finance/periods") : Promise.resolve([] as FinancePeriod[])), [open]);
  const closed = (periods.data ?? []).filter((p) => p.status === "Closed");
  useEffect(() => { if (open) { setMonth(""); setAmount(""); setReason(""); setErr({}); setForm(""); } }, [open]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (!month) n.correctsPeriod = t("Choose the closed month this corrects.");
    if (amount.trim() === "" || !Number.isFinite(Number(amount)) || Number(amount) === 0) n.amount = t("Enter an amount other than zero (negative takes depreciation back).");
    if (reason.trim().length < 10) n.reason = t("Explain the correction (10–500 characters).");
    setErr(n); if (Object.keys(n).length) return;
    setBusy(true);
    const r = await run(() => post(`/api/assets/${asset.id}/finance/adjustments`, { correctsPeriod: month, amount: Number(amount), reason: reason.trim() }), t("Correction posted."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ correctsPeriod: fe.correctsPeriod ?? "", amount: fe.amount ?? "", reason: fe.reason ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Post a correction")} description={`${asset.tag} · ${asset.name}`}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="adjust-form" disabled={busy}>{busy ? t("Saving…") : t("Post correction")}</Button></>}>
      <form id="adjust-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <p className="field-help">{t("The closed month stays as it is. This is booked in the current month and points back at the month it corrects.")}</p>
        <Field label={t("Month being corrected")} htmlFor="aj-month" required error={err.correctsPeriod}>
          <SelectInput id="aj-month" data-autofocus value={month} invalid={!!err.correctsPeriod} placeholder={t("Choose a closed month…")} options={closed.map((p) => ({ value: p.period, label: p.period.slice(0, 7) }))} onChange={(e) => setMonth(e.target.value)} />
        </Field>
        {periods.data && closed.length === 0 && <p className="field-help">{t("No month has been closed yet, so there is nothing to correct. Change an open month by running depreciation again.")}</p>}
        <Field label={t("Amount")} htmlFor="aj-amount" required error={err.amount}><TextInput id="aj-amount" inputMode="decimal" value={amount} invalid={!!err.amount} placeholder="-100000 / 250000" onChange={(e) => setAmount(e.target.value)} /></Field>
        <Field label={t("Reason")} htmlFor="aj-reason" required error={err.reason}><textarea id="aj-reason" rows={3} maxLength={500} className="textarea" value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

/** Tax (fiscal) depreciation group and method for one asset. Calculated, not stored month by month; see the Fiscal depreciation report. */
function FiscalPolicy({ asset, f, manage, onSaved }: { asset: AssetDetail; f: AssetFinance; manage: boolean; onSaved: () => void }) {
  const run = useRun(); const [group, setGroup] = useState(f.fiscalGroup ?? "None"); const [method, setMethod] = useState(f.fiscalMethod && f.fiscalMethod !== "None" ? f.fiscalMethod : "StraightLine");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { setGroup(f.fiscalGroup ?? "None"); setMethod(f.fiscalMethod && f.fiscalMethod !== "None" ? f.fiscalMethod : "StraightLine"); }, [f.fiscalGroup, f.fiscalMethod]);
  const building = FISCAL_GROUPS.find((g) => g.key === group)?.building ?? false;
  const label = FISCAL_GROUPS.find((g) => g.key === (f.fiscalGroup ?? "None"))?.label ?? "Not set";
  async function save(e: React.FormEvent) {
    e.preventDefault(); setErr({}); setForm(""); setBusy(true);
    const r = await run(() => put(`/api/assets/${asset.id}/finance/fiscal`, { group, method: group === "None" ? null : building ? "StraightLine" : method }), t("Tax policy saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onSaved(); return; }
    setErr({ group: r.fields?.group ?? "", method: r.fields?.method ?? "" }); setForm(r.error);
  }
  return (
    <Panel title={t("Tax (fiscal) depreciation")} description={t("Used only for the tax report. It does not change the commercial figures above.")}>
      {manage ? (
        <form className="stack" noValidate onSubmit={save} aria-label={t("Tax depreciation")}>
          {form && <div className="form-alert err" role="alert">{form}</div>}
          <div className="fgrid">
            <Field label={t("Tax group")} htmlFor="fx-group" error={err.group}><SelectInput id="fx-group" value={group} options={FISCAL_GROUPS.map((g) => ({ value: g.key, label: t(g.label) }))} onChange={(e) => setGroup(e.target.value)} /></Field>
            <Field label={t("Tax method")} htmlFor="fx-method" error={err.method}><SelectInput id="fx-method" value={building ? "StraightLine" : method} options={[{ value: "StraightLine", label: t("Straight line") }, ...(building ? [] : [{ value: "DecliningBalance", label: t("Declining balance") }])]} onChange={(e) => setMethod(e.target.value)} /></Field>
          </div>
          <div><Button variant="primary" type="submit" disabled={busy}>{busy ? t("Saving…") : t("Save tax policy")}</Button></div>
        </form>
      ) : <Pairs rows={[[t("Tax group"), t(label)], [t("Tax method"), f.fiscalMethod && f.fiscalMethod !== "None" ? t(METHOD[f.fiscalMethod]) : "—"]]} />}
      {f.fiscalAccumulated !== null && f.fiscalAccumulated !== undefined && <p style={{ marginTop: 8 }}>{t("Tax depreciation so far")}: <b>{money(f.fiscalAccumulated, f.currency)}</b></p>}
    </Panel>
  );
}

/** FIN-001/003 — what the asset is worth on the books, and the rules it is depreciated by (editable until the first month is written). */
export function FinancePanel({ asset, refreshKey, onChanged }: { asset: AssetDetail; refreshKey: number; onChanged: () => void }) {
  const { can } = useAuth(); const run = useRun(); const manage = can("finance.manage");
  const q = useQuery(() => get<AssetFinance>(`/api/assets/${asset.id}/finance`), [asset.id, refreshKey]);
  const [m, setM] = useState("StraightLine"); const [life, setLife] = useState("36"); const [resid, setResid] = useState("0"); const [start, setStart] = useState(""); const [edit, setEdit] = useState(false);
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false); const [adjust, setAdjust] = useState(false);
  const adjs = useQuery(() => get<DepreciationAdjustment[]>(`/api/assets/${asset.id}/finance/adjustments`), [asset.id, refreshKey]);
  const f = q.data;
  useEffect(() => {
    if (!f) return;
    setM(f.method === "None" ? "StraightLine" : f.method); setLife(String(f.usefulLifeMonths ?? 36)); setResid(String(f.residualValue)); setStart(f.start ? f.start.slice(0, 7) : asset.acquisitionDate?.slice(0, 7) ?? ""); setErr({}); setForm("");
  }, [f, asset.acquisitionDate]);
  if (q.error) return <ErrorState message={q.error.message} onRetry={q.reload} />;
  if (!f) return <SkeletonRows rows={4} />;

  async function save(e: React.FormEvent, method = m) {
    e.preventDefault(); setErr({}); setForm(""); setBusy(true);
    const r = await run(() => put(`/api/assets/${asset.id}/finance`, { method, usefulLifeMonths: method === "None" ? null : Number(life), residualValue: Number(resid), start: method === "None" ? null : `${start}-01` }), t("Policy saved."), { silent: true });
    setBusy(false);
    if (r.ok) { setEdit(false); q.reload(); onChanged(); return; }
    const fe = r.fields ?? {}; setErr({ method: fe.method ?? "", usefulLifeMonths: fe.usefulLifeMonths ?? "", residualValue: fe.residualValue ?? "", start: fe.start ?? "" }); setForm(r.error);
  }
  return (
    <div className="stack">
      <Panel title={t("Book value")}>
        <Pairs rows={[
          [t("Cost"), f.cost === null ? t("Not recorded") : money(f.cost, f.currency)], [t("Accumulated depreciation"), money(f.accumulated, f.currency)], [t("Book value"), f.bookValue === null ? "—" : money(f.bookValue, f.currency)],
          ...((f.adjustments ?? 0) !== 0 ? [[t("Corrections included"), money(f.adjustments ?? 0, f.currency)] as [string, React.ReactNode]] : []),
          [t("Months written"), f.entries], [t("Next charge"), f.nextAmount === null ? "—" : `${money(f.nextAmount, f.currency)} · ${f.nextPeriod?.slice(0, 7)}`],
        ]} />
      </Panel>
      <Panel title={t("Depreciation policy")} description={f.reason && !f.eligible ? t("Not depreciated: {reason}.", { reason: t(f.reason) }) : undefined}
        actions={manage && !f.policyLocked && !edit ? <Button size="sm" onClick={() => setEdit(true)}>{t("Set policy")}</Button> : undefined}>
        {!edit ? (
          <Pairs rows={[[t("Method"), t(METHOD[f.method])], [t("Useful life"), f.usefulLifeMonths ? t("{n} months", { n: f.usefulLifeMonths }) : "—"], [t("Residual value"), money(f.residualValue, f.currency)], [t("Starts"), f.start ? fmtDate(f.start) : "—"]]} />
        ) : (
          <form className="stack" noValidate onSubmit={save} aria-label={t("Depreciation policy")}>
            {form && <div className="form-alert err" role="alert">{form}</div>}
            <div className="fgrid">
              <Field label={t("Method")} htmlFor="fp-method" error={err.method}><SelectInput id="fp-method" value={m} options={["StraightLine", "DecliningBalance"].map((v) => ({ value: v, label: t(METHOD[v]) }))} onChange={(e) => setM(e.target.value)} /></Field>
              <Field label={t("Useful life (months)")} htmlFor="fp-life" required error={err.usefulLifeMonths}><TextInput id="fp-life" type="number" min={1} value={life} onChange={(e) => setLife(e.target.value)} /></Field>
              <Field label={t("Residual value")} htmlFor="fp-resid" error={err.residualValue}><TextInput id="fp-resid" inputMode="decimal" value={resid} onChange={(e) => setResid(e.target.value)} /></Field>
              <Field label={t("Put into use (month)")} htmlFor="fp-start" required error={err.start}><TextInput id="fp-start" type="month" value={start} onChange={(e) => setStart(e.target.value)} /></Field>
            </div>
            <div className="row" style={{ gap: 8 }}><Button variant="primary" type="submit" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button><Button type="button" onClick={() => setEdit(false)}>{t("Cancel")}</Button>
              {f.method !== "None" && <Button type="button" variant="danger-outline" disabled={busy} onClick={(e) => void save(e as unknown as React.FormEvent, "None")}>{t("Stop depreciating")}</Button>}</div>
          </form>
        )}
        {f.policyLocked && f.entries > 0 && <p className="field-help" style={{ marginTop: 8 }}>{t("Depreciation has started, so the policy is locked to keep past figures true.")}</p>}
      </Panel>
      <FiscalPolicy asset={asset} f={f} manage={manage && !asset.archived} onSaved={() => { q.reload(); onChanged(); }} />
      {(f.entries > 0 || (adjs.data?.length ?? 0) > 0) && (
        <Panel title={t("Corrections")} description={t("Fixes to months that were already closed. Each is booked in the month it was posted.")}
          actions={manage && !asset.archived && f.entries > 0 && f.eligible ? <Button size="sm" onClick={() => setAdjust(true)}>{t("Post a correction")}</Button> : undefined}>
          {adjs.error ? <ErrorState message={adjs.error.message} onRetry={adjs.reload} /> : !adjs.data ? <SkeletonRows rows={2} /> : adjs.data.length === 0 ? <p className="muted">{t("No corrections.")}</p> : (
            <table className="tbl" aria-label={t("Corrections")}>
              <thead><tr><th>{t("Corrects")}</th><th>{t("Booked in")}</th><th>{t("Amount")}</th><th>{t("Reason")}</th></tr></thead>
              <tbody>{adjs.data.map((x) => <tr key={x.id}><td>{x.correctsPeriod.slice(0, 7)}</td><td>{x.period.slice(0, 7)}</td><td>{money(x.amount, x.currency)}</td><td>{x.reason}<small className="sub">{x.createdByName ?? "—"} · {fmtDateTime(x.createdAt)}</small></td></tr>)}</tbody>
            </table>)}
        </Panel>
      )}
      <AdjustmentDrawer open={adjust} onClose={() => setAdjust(false)} asset={asset} onDone={() => { q.reload(); adjs.reload(); onChanged(); }} />
    </div>
  );
}

/** FIN-005 — ask for an asset that is pending disposal to leave the books. Someone else with finance authority decides. */
export function DisposalDrawer({ open, onClose, onDone, asset }: { open: boolean; onClose: () => void; onDone: () => void; asset: AssetDetail }) {
  const run = useRun(); const [kind, setKind] = useState("Scrapped"); const [date, setDate] = useState(""); const [proceeds, setProceeds] = useState("0"); const [note, setNote] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setKind("Scrapped"); setDate(new Date().toISOString().slice(0, 10)); setProceeds("0"); setNote(""); setErr({}); setForm(""); } }, [open]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm(""); setBusy(true);
    const r = await run(() => post(`/api/assets/${asset.id}/disposal`, { kind, date, proceeds: Number(proceeds), note: note.trim() || null }), t("Disposal requested."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ kind: fe.kind ?? "", date: fe.date ?? "", proceeds: fe.proceeds ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Request disposal")} description={`${asset.tag} · ${asset.name}`}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="disposal-form" disabled={busy}>{busy ? t("Saving…") : t("Send request")}</Button></>}>
      <form id="disposal-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("How is it leaving?")} htmlFor="dq-kind" error={err.kind}><SelectInput id="dq-kind" data-autofocus value={kind} options={["Sold", "Donated", "Scrapped", "Lost"].map((v) => ({ value: v, label: t(v) }))} onChange={(e) => setKind(e.target.value)} /></Field>
        <div className="fgrid">
          <Field label={t("Date it left")} htmlFor="dq-date" required error={err.date}><TextInput id="dq-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} /></Field>
          <Field label={t("Amount received")} htmlFor="dq-proceeds" error={err.proceeds}><TextInput id="dq-proceeds" inputMode="decimal" value={proceeds} onChange={(e) => setProceeds(e.target.value)} /></Field>
        </div>
        <Field label={t("Note")} htmlFor="dq-note"><textarea id="dq-note" rows={3} maxLength={500} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}
