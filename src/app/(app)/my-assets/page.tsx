"use client";

import { useListView, useClampPage } from "@/lib/list-view";
import { ListBar, ListPager, ServerPager } from "@/components/data/list-view";
import { useState } from "react";
import Link from "next/link";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Overlay } from "@/components/ui/overlay";
import { Field, SelectInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { get, post } from "@/lib/api/client";
import type { MyAssetItem, MyStockIssue } from "@/lib/api/types";
import { ReadingDrawer, meterText, renewalLabel } from "@/components/assets/vehicle";
import { qtyText } from "@/components/assets/stock";
import { FuelDrawer } from "@/components/assets/fuel";
import { useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

function ReportDrawer({ asset, onClose }: { asset: MyAssetItem | null; onClose: () => void }) {
  const run = useRun(); const [kind, setKind] = useState("ReportDamaged"); const [reason, setReason] = useState(""); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setErr("");
    if (!asset) return;
    if (reason.trim().length < 10) { setErr(t("Explain what happened (at least 10 characters).")); return; }
    setBusy(true);
    const r = await run(() => post("/api/asset-requests", { kind, assetId: asset.id, reason }), t("Report sent. Someone will review it."), { silent: true });
    setBusy(false);
    if (!r.ok) { setErr(r.error); return; }
    setReason(""); setKind("ReportDamaged"); onClose();
  }
  return (
    <Overlay open={!!asset} onClose={onClose} side="right" title={t("Report a problem")} description={asset ? `${asset.tag} · ${asset.name}` : undefined}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="report-form" disabled={busy}>{busy ? t("Sending…") : t("Send report")}</Button></>}>
      <form id="report-form" className="stack" noValidate onSubmit={submit}>
        {err && <div className="form-alert err" role="alert">{err}</div>}
        <Field label={t("What happened?")} htmlFor="rp-kind">
          <SelectInput id="rp-kind" data-autofocus value={kind} options={[{ value: "ReportDamaged", label: t("It is damaged") }, { value: "ReportLost", label: t("It is lost or stolen") }]} onChange={(e) => setKind(e.target.value)} />
        </Field>
        <Field label={t("Tell us more")} htmlFor="rp-reason" required><textarea id="rp-reason" rows={4} maxLength={500} className="textarea" value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

/** APD and supplies handed to the signed-in person (consumables are not returned, so this is a record, not something they hold). Shown only when there is something. */
function SuppliesPanel() {
  const q = useQuery(() => get<MyStockIssue[]>("/api/me/stock-issues"), []);
  if (!q.data || q.data.length === 0) return null;
  return (
    <div style={{ marginTop: 16 }}>
      <Panel title={t("Supplies given to you")} description={t("APD and other supplies handed to you, newest first.")}>
        <ul className="mini-list">{q.data.slice(0, 30).map((m) => (
          <li key={m.id}><div><strong>{m.name}</strong><small>{m.code} · {m.group} · {m.locationName}{m.note ? ` · ${m.note}` : ""}</small></div><span className="row" style={{ gap: 10 }}><b>{qtyText(m.qty, m.unit)}</b><small className="muted">{fmtDateTime(m.ts)}</small></span></li>
        ))}</ul>
      </Panel>
    </div>
  );
}

/** CUS-008 — what the signed-in person holds right now. Everyone can open this page; it only ever shows their own assets and never costs. */
export default function MyAssetsPage() {
  const q = useQuery(() => get<MyAssetItem[]>("/api/me/assets"), []);
  const [report, setReport] = useState<MyAssetItem | null>(null); const [reading, setReading] = useState<MyAssetItem | null>(null); const [fuel, setFuel] = useState<MyAssetItem | null>(null);
  const rows = q.data ?? []; const run = useRun();
  const view = useListView(rows, { text: (a) => `${a.tag} ${a.name} ${a.categoryName} ${a.locationName ?? ""} ${a.receiptNo ?? ""}`, filters: { category: (a) => a.categoryName, receipt: (a) => (a.acknowledgedAt ? "Confirmed" : "Not confirmed") } });
  const todo = rows.filter((a) => !a.acknowledgedAt && a.receiptNo);
  const confirmAll = async () => { if ((await run(async () => { for (const a of todo) await post(`/api/assignments/${a.assignmentId}/acknowledge`); return true; }, t("{n} receipts confirmed.", { n: todo.length }))).ok) q.reload(); };
  const confirm = async (a: MyAssetItem) => { if ((await run(() => post(`/api/assignments/${a.assignmentId}/acknowledge`), t("Thank you. Receipt confirmed."))).ok) q.reload(); };
  const cols: Column<MyAssetItem>[] = [
    { key: "tag", header: t("Tag"), cell: (a) => <b>{a.tag}</b> },
    { key: "name", header: t("Asset"), cell: (a) => <>{a.name}<small className="sub">{a.categoryName}</small></> },
    { key: "loc", header: t("Location"), className: "hide-sm", cell: (a) => a.locationName ?? "—" },
    { key: "since", header: t("With you since"), cell: (a) => fmtDate(a.assignedAt) },
    { key: "due", header: t("Return by"), className: "hide-sm", cell: (a) => (a.dueDate ? fmtDate(a.dueDate) : "—") },
    { key: "cond", header: t("Condition"), className: "hide-md", cell: (a) => t(a.conditionOut) },
    ...(rows.some((a) => a.meterUnit !== "None" || a.nextRenewalOn) ? [{ key: "veh", header: t("Meter & documents"), className: "hide-sm", cell: (a: MyAssetItem) => (
      <>{a.meterUnit !== "None" ? meterText(a.meterValue, a.meterUnit) : "—"}{a.nextRenewalOn && a.nextRenewalKind && <small className="sub">{t("{doc} ends {date}", { doc: renewalLabel(a.nextRenewalKind, a.nextRenewalTitle), date: fmtDate(a.nextRenewalOn) })}</small>}</>
    ) }] : []),
    { key: "rc", header: t("Receipt"), className: "hide-sm", cell: (a) => a.receiptNo ? <><Link href={`/assets/receipt/${a.assignmentId}`}>{a.receiptNo}</Link>{a.acknowledgedAt ? <small className="sub">{t("Confirmed {date}", { date: fmtDate(a.acknowledgedAt) })}</small> : <small className="sub">{t("Not confirmed yet")}</small>}</> : "—" },
    { key: "act", header: "", cell: (a) => <span className="row" style={{ gap: 6 }}>{!a.acknowledgedAt && a.receiptNo && <Button size="sm" variant="primary" onClick={() => confirm(a)}>{t("Confirm receipt")}</Button>}{a.meterUnit !== "None" && <Button size="sm" onClick={() => setReading(a)}>{a.meterUnit === "Hours" ? t("Record hours") : t("Record km")}</Button>}{a.meterUnit === "Km" && <Button size="sm" onClick={() => setFuel(a)}>{t("Log fuel")}</Button>}<Button size="sm" onClick={() => setReport(a)}>{t("Report a problem")}</Button></span> },
  ];
  return (
    <>
      <PageHeader title={t("My Assets")} description={t("Equipment that is with you right now.")} actions={todo.length > 1 ? <Button variant="primary" onClick={confirmAll}>{t("Confirm all {n} receipts", { n: todo.length })}</Button> : undefined} />
      <Panel>
        {rows.length > 0 && <ListBar view={view} label={t("Search my assets")} placeholder={t("Search by tag, name or location…")} filters={{ category: t("Categories"), receipt: t("Receipts") }} />}
        {!q.loading && !q.error && rows.length === 0
          ? <EmptyState title={t("Nothing with you")} description={t("Assets handed to you appear here.")} />
          : <DataTable label={t("My assets")} columns={cols} rows={view.pageRows} emptyMessage={t("Nothing matches your search.")} rowKey={(a) => a.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
        <ListPager view={view} noun={t("assets")} />
      </Panel>
      <SuppliesPanel />
      <ReportDrawer asset={report} onClose={() => setReport(null)} />
      <ReadingDrawer open={!!reading} assetId={reading?.id ?? ""} label={reading ? `${reading.tag} · ${reading.name}` : undefined} unit={reading?.meterUnit ?? "None"} current={reading?.meterValue ?? null} onClose={() => setReading(null)} onDone={q.reload} />
      <FuelDrawer open={!!fuel} assetId={fuel?.id ?? ""} label={fuel ? `${fuel.tag} · ${fuel.name}` : undefined} onClose={() => setFuel(null)} onDone={q.reload} />
    </>
  );
}
