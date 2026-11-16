"use client";

import { useListView, useClampPage } from "@/lib/list-view";
import { ListBar, ListPager, ServerPager } from "@/components/data/list-view";
import { useState } from "react";
import Link from "next/link";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Tabs } from "@/components/ui/tabs";
import { Overlay } from "@/components/ui/overlay";
import { Field } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { Require } from "@/components/page-guard";
import { get, post } from "@/lib/api/client";
import type { DisposalRow, Paged } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const TONE: Record<DisposalRow["status"], BadgeTone> = { Requested: "orange", Approved: "green", Rejected: "red" };
const LABEL: Record<DisposalRow["status"], string> = { Requested: "Waiting", Approved: "Approved", Rejected: "Rejected" };
const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${n}`; } };

export default function DisposalsPage() {
  const { can, user } = useAuth(); const run = useRun(); const decide = can("disposal.approve");
  const [status, setStatus] = useState<"Requested" | "all">("Requested"); const [k, setK] = useState(0);
  const [page, setPage] = useState(1);
  const q = useQuery(() => get<Paged<DisposalRow>>("/api/disposals", { status, page, pageSize: 25 }), [status, page, k]);
  useClampPage(q.data?.total, 25, page, setPage);
  const [sel, setSel] = useState<{ row: DisposalRow; approve: boolean } | null>(null); const [note, setNote] = useState(""); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  async function submit() {
    if (!sel) return; setBusy(true); setErr("");
    const r = await run(() => post(`/api/disposals/${sel.row.id}/${sel.approve ? "approve" : "reject"}`, { note: note.trim() || null }), sel.approve ? t("Disposal approved.") : t("Disposal rejected."), { silent: true });
    setBusy(false); if (!r.ok) { setErr(r.error); return; } setSel(null); setK((n) => n + 1);
  }
  const rows = q.data?.data ?? [];
  const cols: Column<DisposalRow>[] = [
    { key: "a", header: t("Asset"), cell: (r) => <Link href={`/assets/${r.assetId}`}><b>{r.tag}</b> · {r.name}</Link> },
    { key: "k", header: t("How"), cell: (r) => t(r.kind) }, { key: "d", header: t("Date"), className: "hide-sm", cell: (r) => fmtDate(r.date) },
    { key: "p", header: t("Received"), cell: (r) => money(r.proceeds, r.currency) },
    { key: "b", header: t("Book value"), className: "hide-md", cell: (r) => (r.bookValue === null ? "—" : money(r.bookValue, r.currency)) },
    { key: "g", header: t("Gain / loss"), className: "hide-md", cell: (r) => (r.gainLoss === null ? "—" : <span style={{ color: r.gainLoss < 0 ? "#ef4444" : "#16a34a" }}>{money(r.gainLoss, r.currency)}</span>) },
    { key: "s", header: t("Status"), cell: (r) => <Badge tone={TONE[r.status]}>{t(LABEL[r.status])}</Badge> },
    { key: "r", header: t("Requested by"), className: "hide-md", cell: (r) => r.requestedByName ?? "—" },
    { key: "x", header: "", cell: (r) => decide && r.status === "Requested" && r.requestedById && r.requestedById === user?.id ? <small className="muted">{t("Your request: someone else decides")}</small> : decide && r.status === "Requested" ? <span className="row" style={{ gap: 6 }}><Button size="sm" variant="primary" onClick={() => { setSel({ row: r, approve: true }); setNote(""); setErr(""); }}>{t("Approve")}</Button><Button size="sm" variant="danger-outline" onClick={() => { setSel({ row: r, approve: false }); setNote(""); setErr(""); }}>{t("Reject")}</Button></span> : null },
  ];
  return (
    <Require perm="finance.read">
      <PageHeader title={t("Disposals")} description={t("Assets leaving the books. Approving fixes the book value and the gain or loss, and the asset is closed for good. You can't decide your own request.")} />
      <Panel>
        <Tabs variant="segmented" label={t("Status")} value={status} onChange={(s) => { setStatus(s); setPage(1); }} items={[{ key: "Requested", label: t("Waiting") }, { key: "all", label: t("All") }]} />
        {!q.loading && !q.error && rows.length === 0 ? <EmptyState title={t("No disposals")} description={t("Assets pending disposal can be requested from their page.")} />
          : <DataTable label={t("Disposals")} columns={cols} rows={rows} rowKey={(r) => r.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
        <ServerPager page={page} size={25} total={q.data?.total ?? 0} onPage={setPage} noun={t("disposals")} />
      </Panel>
      <Overlay open={!!sel} onClose={() => setSel(null)} side="right" title={sel?.approve ? t("Approve disposal") : t("Reject disposal")} description={sel ? `${sel.row.tag} · ${sel.row.name}` : undefined}
        footer={<><Button onClick={() => setSel(null)}>{t("Cancel")}</Button><Button variant={sel?.approve ? "primary" : "danger"} disabled={busy} onClick={submit}>{busy ? t("Saving…") : sel?.approve ? t("Approve") : t("Reject")}</Button></>}>
        <div className="stack">
          {err && <div className="form-alert err" role="alert">{err}</div>}
          {sel?.approve && <p className="field-help">{t("Depreciation is brought up to the disposal month, then the asset leaves the books.")}</p>}
          <Field label={t("Note (optional)")} htmlFor="dp-note"><textarea id="dp-note" rows={3} maxLength={500} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
        </div>
      </Overlay>
    </Require>
  );
}
