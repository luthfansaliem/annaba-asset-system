"use client";

import { useEffect, useState } from "react";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Overlay } from "@/components/ui/overlay";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get, post, put } from "@/lib/api/client";
import type { AssetDetail, AssetFinance } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${n}`; } };
const METHOD: Record<string, string> = { None: "Not depreciated", StraightLine: "Straight line", DecliningBalance: "Declining balance" };
function Pairs({ rows }: { rows: [string, React.ReactNode][] }) {
  return <div className="kv wide">{rows.map(([k, v]) => <span key={k} style={{ display: "contents" }}><span>{k}</span><b>{v ?? "—"}</b></span>)}</div>;
}

/** FIN-001/003 — what the asset is worth on the books, and the rules it is depreciated by (editable until the first month is written). */
export function FinancePanel({ asset, refreshKey, onChanged }: { asset: AssetDetail; refreshKey: number; onChanged: () => void }) {
  const { can } = useAuth(); const run = useRun(); const manage = can("finance.manage");
  const q = useQuery(() => get<AssetFinance>(`/api/assets/${asset.id}/finance`), [asset.id, refreshKey]);
  const [m, setM] = useState("StraightLine"); const [life, setLife] = useState("36"); const [resid, setResid] = useState("0"); const [start, setStart] = useState(""); const [edit, setEdit] = useState(false);
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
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
