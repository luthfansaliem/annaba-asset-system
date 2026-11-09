"use client";

import { useState } from "react";
import { Download, Play } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Card, Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { DataTable, type Column } from "@/components/data/data-table";
import { Pagination } from "@/components/data/pagination";
import { EmptyState } from "@/components/data/empty-state";
import { Require } from "@/components/page-guard";
import { get, post, put } from "@/lib/api/client";
import type { DepreciationAdjustment, DepreciationPage, DepreciationRow, FinancePeriod, FinanceSettings, FinanceSummary } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useDebounced, useQuery } from "@/lib/hooks";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const money = (n: number, cur = "IDR") => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${n}`; } };
const monthOf = (d = new Date()) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}`;
const METHOD: Record<string, string> = { StraightLine: "Straight line", DecliningBalance: "Declining balance" };

function Tile({ label, value, hint }: { label: string; value: React.ReactNode; hint?: string }) {
  return <Card className="stat"><div><small>{label}</small><div className={typeof value === "string" && value.length > 10 ? "v long" : "v"}>{value}</div>{hint && <div className="lbl">{hint}</div>}</div></Card>;
}

function SettingsPanel({ onSaved }: { onSaved: () => void }) {
  const run = useRun(); const s = useQuery(() => get<FinanceSettings>("/api/finance/settings"), []);
  const [thr, setThr] = useState<string | null>(null); const [method, setMethod] = useState<string | null>(null); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  if (!s.data) return null;
  const tv = thr ?? String(s.data.capitalizationThreshold); const mv = method ?? s.data.defaultMethod;
  async function save(e: React.FormEvent) {
    e.preventDefault(); setErr(""); setBusy(true);
    const r = await run(() => put("/api/finance/settings", { capitalizationThreshold: Number(tv), defaultMethod: mv }), t("Settings saved."), { silent: true });
    setBusy(false); if (!r.ok) { setErr(r.error); return; } setThr(null); setMethod(null); s.reload(); onSaved();
  }
  return (
    <Panel title={t("Finance settings")} description={t("Assets that cost less than the threshold are tracked but not depreciated.")}>
      <form className="fgrid" noValidate onSubmit={save} aria-label={t("Finance settings")}>
        {err && <div className="form-alert err full" role="alert">{err}</div>}
        <Field label={t("Capitalization threshold (IDR)")} htmlFor="fs-thr"><TextInput id="fs-thr" inputMode="decimal" value={tv} onChange={(e) => setThr(e.target.value)} /></Field>
        <Field label={t("Default method")} htmlFor="fs-method"><SelectInput id="fs-method" value={mv} options={Object.entries(METHOD).map(([v, l]) => ({ value: v, label: t(l) }))} onChange={(e) => setMethod(e.target.value)} /></Field>
        <div><Button variant="primary" type="submit" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></div>
      </form>
    </Panel>
  );
}

export default function DepreciationPageRoute() {
  const { can } = useAuth(); const run = useRun(); const manage = can("finance.manage");
  const [month, setMonth] = useState(monthOf()); const [q, setQ] = useState(""); const dq = useDebounced(q, 250); const [page, setPage] = useState(1); const [k, setK] = useState(0); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const period = `${month}-01`;
  const sum = useQuery(() => get<FinanceSummary>("/api/finance/summary"), [k]);
  const periods = useQuery(() => get<FinancePeriod[]>("/api/finance/periods"), [k]);
  const list = useQuery(() => get<DepreciationPage>("/api/finance/depreciation", { period, q: dq.trim() || undefined, page, pageSize: 25 }), [period, dq, page, k]);
  const adjs = useQuery(() => get<DepreciationAdjustment[]>("/api/finance/adjustments", { period }), [period, k]);
  const bump = () => setK((n) => n + 1);
  const rows = list.data?.data ?? []; const total = list.data?.total ?? 0; const pageCount = Math.max(1, Math.ceil(total / 25)); const closed = list.data?.periodStatus === "Closed";

  async function runNow() {
    const r = await run(() => post<{ created: number; assets: number; skippedClosed: number }>("/api/finance/depreciation/run", { period }), undefined);
    if (r.ok) { const d = r.data; setConfirm({ title: t("Depreciation run"), confirmLabel: t("OK"), body: <>{t("{created} entries written for {assets} assets.", { created: d.created, assets: d.assets })}{d.skippedClosed > 0 && <><br />{t("{n} entries were skipped because their month is closed.", { n: d.skippedClosed })}</>}</>, onConfirm: () => {} }); bump(); }
  }
  const close = () => setConfirm({
    title: t("Close {month}?", { month }), confirmLabel: t("Close month"), danger: true, body: <>{t("After closing, nothing in this month can be added or changed.")}</>,
    onConfirm: async () => { if ((await run(() => post(`/api/finance/periods/${period}/close`), t("Month closed."))).ok) bump(); },
  });
  const cols: Column<DepreciationRow>[] = [
    { key: "tag", header: t("Tag"), cell: (r) => <b>{r.tag}</b> }, { key: "name", header: t("Asset"), cell: (r) => r.name },
    { key: "m", header: t("Method"), className: "hide-md", cell: (r) => t(METHOD[r.method] ?? r.method) },
    { key: "a", header: t("Depreciation"), cell: (r) => money(r.amount, r.currency) }, { key: "acc", header: t("Accumulated"), className: "hide-sm", cell: (r) => money(r.accumulatedAfter, r.currency) },
    { key: "b", header: t("Book value"), cell: (r) => money(r.bookValueAfter, r.currency) },
  ];
  return (
    <Require perm="finance.read">
      <PageHeader title={t("Depreciation")} description={t("Monthly depreciation of fixed assets. Figures are exported for your accounting system; nothing is posted here.")}
        actions={<div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
          <a className="btn" href={`/api/finance/depreciation/export?period=${period}`} download><Download size={16} /> {t("Export CSV")}</a>
          {manage && !closed && <Button variant="primary" onClick={runNow}><Play size={15} /> {t("Run depreciation")}</Button>}
        </div>} />
      {sum.data && (
        <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fit,minmax(180px,1fr))", gap: 12, marginBottom: 14 }}>
          <Tile label={t("Depreciating assets")} value={sum.data.depreciating} /><Tile label={t("Below threshold")} value={sum.data.belowThreshold} /><Tile label={t("Without a policy")} value={sum.data.noPolicy} hint={t("Cost is above the threshold")} />
          {sum.data.totals.map((c) => <Tile key={c.currency} label={t("Book value ({cur})", { cur: c.currency })} value={money(c.bookValue, c.currency)} hint={`${t("Cost")} ${money(c.cost, c.currency)} · ${t("Accumulated")} ${money(c.accumulated, c.currency)}`} />)}
        </div>
      )}
      {manage && <div style={{ marginBottom: 14 }}><SettingsPanel onSaved={bump} /></div>}
      <Panel title={t("Month")} actions={manage && closed === false && total > 0 ? <Button size="sm" variant="danger-outline" onClick={close}>{t("Close month")}</Button> : undefined}>
        <div className="row" style={{ gap: 12, flexWrap: "wrap", marginBottom: 10, alignItems: "end" }}>
          <Field label={t("Month")} htmlFor="dp-month"><TextInput id="dp-month" type="month" value={month} onChange={(e) => { setMonth(e.target.value || monthOf()); setPage(1); }} /></Field>
          <div className="fld search-f"><input aria-label={t("Search assets")} placeholder={t("Search by tag or name…")} value={q} onChange={(e) => { setQ(e.target.value); setPage(1); }} /></div>
          {closed ? <Badge tone="gray">{t("Closed")}</Badge> : <Badge tone="green">{t("Open")}</Badge>}
          {list.data && <b>{t("Total")}: {(list.data.totals ?? []).map((c) => money(c.amount, c.currency)).join(" · ") || money(0)}</b>}
        </div>
        {!list.loading && !list.error && rows.length === 0 ? <EmptyState title={t("Nothing for this month")} description={manage ? t("Run depreciation to write this month's figures.") : t("No figures have been written for this month.")} />
          : <DataTable label={t("Depreciation entries")} columns={cols} rows={rows} rowKey={(r) => r.id} loading={list.data === undefined && list.loading} error={list.error?.message ?? null} onRetry={list.reload} />}
        {rows.length > 0 && <Pagination page={Math.min(page, pageCount)} pageCount={pageCount} onPageChange={setPage} pageSize={25} pageSizeOptions={[25]} summary={`Showing ${(page - 1) * 25 + 1}–${Math.min(page * 25, total)} of ${total} entries`} />}
      </Panel>
      {adjs.data && adjs.data.length > 0 && (
        <Panel title={t("Corrections booked this month")} description={t("Fixes to months that were already closed.")}>
          <table className="tbl" aria-label={t("Corrections booked this month")}>
            <thead><tr><th>{t("Asset")}</th><th>{t("Corrects")}</th><th>{t("Amount")}</th><th className="hide-sm">{t("Reason")}</th></tr></thead>
            <tbody>{adjs.data.map((x) => <tr key={x.id}><td><b>{x.tag}</b><small className="sub">{x.name}</small></td><td>{x.correctsPeriod.slice(0, 7)}</td><td>{money(x.amount, x.currency)}</td><td className="hide-sm">{x.reason}</td></tr>)}</tbody>
          </table>
        </Panel>
      )}
      {periods.data && periods.data.length > 0 && (
        <Panel title={t("Months with figures")}>
          <table className="tbl" aria-label={t("Months with figures")}>
            <thead><tr><th>{t("Month")}</th><th>{t("Entries")}</th><th>{t("Depreciation")}</th><th>{t("Status")}</th></tr></thead>
            <tbody>{periods.data.map((p) => <tr key={p.period}><td><button type="button" className="link-btn" onClick={() => { setMonth(p.period.slice(0, 7)); setPage(1); }}>{p.period.slice(0, 7)}</button></td><td>{p.entries}</td><td>{(p.amounts ?? []).map((c) => money(c.amount, c.currency)).join(" · ") || money(0)}</td><td>{p.status === "Closed" ? <Badge tone="gray">{t("Closed")}</Badge> : <Badge tone="green">{t("Open")}</Badge>}</td></tr>)}</tbody>
          </table>
        </Panel>
      )}
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Require>
  );
}
