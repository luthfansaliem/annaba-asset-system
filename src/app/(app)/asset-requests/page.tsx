"use client";

import { useListView, useClampPage } from "@/lib/list-view";
import { ListBar, ListPager, ServerPager } from "@/components/data/list-view";
import { useState } from "react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Tabs } from "@/components/ui/tabs";
import { Overlay } from "@/components/ui/overlay";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { get, post } from "@/lib/api/client";
import type { AssetListItem, AssetRequestItem, Paged } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const TONE: Record<AssetRequestItem["status"], BadgeTone> = { Pending: "orange", Approved: "blue", Rejected: "red", Cancelled: "gray", Fulfilled: "green" };
const STATUS_LABEL: Record<AssetRequestItem["status"], string> = { Pending: "Pending", Approved: "Approved", Rejected: "Rejected", Cancelled: "Cancelled", Fulfilled: "Done" };
const KIND_LABEL: Record<AssetRequestItem["kind"], string> = { NewAsset: "Equipment", ReportDamaged: "Damaged", ReportLost: "Lost" };
const StatusBadge = ({ s }: { s: AssetRequestItem["status"] }) => <Badge tone={TONE[s]}>{t(STATUS_LABEL[s])}</Badge>;
const what = (r: AssetRequestItem) => (r.kind === "NewAsset" ? r.categoryName ?? "—" : `${r.assetTag ?? ""} ${r.assetName ?? ""}`.trim());

function RequestForm({ onDone }: { onDone: () => void }) {
  const run = useRun(); const cats = useQuery(() => get<{ id: string; name: string }[]>("/api/asset-requests/categories"), []);
  const [categoryId, setCategoryId] = useState(""); const [reason, setReason] = useState(""); const [needed, setNeeded] = useState(""); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setErr("");
    if (!categoryId) { setErr(t("Choose what kind of asset you need.")); return; }
    if (reason.trim().length < 10) { setErr(t("Explain why you need it (at least 10 characters).")); return; }
    setBusy(true);
    const r = await run(() => post("/api/asset-requests", { kind: "NewAsset", categoryId, reason, neededBy: needed || null }), t("Request sent. Someone will review it."), { silent: true });
    setBusy(false);
    if (!r.ok) { setErr(r.error); return; }
    setCategoryId(""); setReason(""); setNeeded(""); onDone();
  }
  return (
    <Panel title={t("Request equipment")} description={t("Ask for something you need. To report a damaged or lost item you hold, use My Assets.")}>
      <form className="stack" noValidate onSubmit={submit} aria-label={t("Request equipment")}>
        {err && <div className="form-alert err" role="alert">{err}</div>}
        <div className="fgrid">
          <Field label={t("What do you need?")} htmlFor="rq-cat" required>
            <SelectInput id="rq-cat" value={categoryId} placeholder={t("Choose a kind of asset…")} options={(cats.data ?? []).map((c) => ({ value: c.id, label: c.name }))} onChange={(e) => setCategoryId(e.target.value)} />
          </Field>
          <Field label={t("Needed by")} htmlFor="rq-needed"><TextInput id="rq-needed" type="date" value={needed} onChange={(e) => setNeeded(e.target.value)} /></Field>
        </div>
        <Field label={t("Why do you need it?")} htmlFor="rq-reason" required><textarea id="rq-reason" rows={3} maxLength={500} className="textarea" value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
        <div><Button variant="primary" type="submit" disabled={busy || !cats.data}>{busy ? t("Sending…") : t("Send request")}</Button></div>
      </form>
    </Panel>
  );
}

function Mine({ refreshKey, onChange }: { refreshKey: number; onChange: () => void }) {
  const run = useRun(); const q = useQuery(() => get<AssetRequestItem[]>("/api/asset-requests/mine"), [refreshKey]);
  const cols: Column<AssetRequestItem>[] = [
    { key: "k", header: t("Type"), cell: (r) => t(KIND_LABEL[r.kind]) },
    { key: "w", header: t("About"), cell: (r) => <b>{what(r)}</b> },
    { key: "s", header: t("Status"), cell: (r) => <StatusBadge s={r.status} /> },
    { key: "r", header: t("Reason"), className: "hide-sm", cell: (r) => r.reason },
    { key: "d", header: t("Decision"), className: "hide-md", cell: (r) => (r.decidedAt ? `${r.decidedByName ?? "—"}${r.decisionNote ? `: ${r.decisionNote}` : ""}` : "—") },
    { key: "t", header: t("Sent"), cell: (r) => fmtDateTime(r.createdAt) },
    { key: "a", header: "", cell: (r) => r.status === "Pending" ? <Button size="sm" onClick={async () => { if ((await run(() => post(`/api/asset-requests/${r.id}/cancel`), t("Request cancelled."))).ok) { q.reload(); onChange(); } }}>{t("Cancel")}</Button> : null },
  ];
  const rows = q.data ?? [];
  const view = useListView(rows, { text: (r) => Object.values(r as Record<string, unknown>).filter((v) => typeof v === "string" || typeof v === "number").join(" "), filters: { status: (r) => String((r as { status?: string }).status ?? "") } });
  return (
    <Panel title={t("My requests")}>
      {rows.length > 0 && <ListBar view={view} label={t("Search my requests")} filters={{ status: t("Statuses") }} />}
      {!q.loading && !q.error && rows.length === 0 ? <EmptyState title={t("No requests yet")} description={t("Requests and reports you send appear here.")} />
        : <DataTable label={t("My asset requests")} columns={cols} rows={view.pageRows} emptyMessage={t("Nothing matches your search.")} rowKey={(r) => r.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
      <ListPager view={view} noun={t("requests")} />
    </Panel>
  );
}

function FulfilDrawer({ item, onClose, onDone }: { item: AssetRequestItem | null; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [assetId, setAssetId] = useState(""); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  const stock = useQuery(() => (item?.categoryId ? get<Paged<AssetListItem>>("/api/assets", { categoryId: item.categoryId, status: "InStock", pageSize: 100, sort: "tag" }) : Promise.resolve(undefined)), [item?.id]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setErr("");
    if (!item || !assetId) { setErr(t("Choose the asset to hand over.")); return; }
    setBusy(true);
    const r = await run(() => post(`/api/asset-requests/${item.id}/fulfil`, { assetId }), t("Asset handed over."), { silent: true });
    setBusy(false);
    if (!r.ok) { setErr(r.error); return; }
    setAssetId(""); onClose(); onDone();
  }
  const list = stock.data?.data ?? [];
  return (
    <Overlay open={!!item} onClose={onClose} side="right" title={t("Hand over an asset")} description={item ? `${item.requesterName} · ${item.categoryName ?? ""}` : undefined}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="fulfil-form" disabled={busy || list.length === 0}>{busy ? t("Saving…") : t("Hand over")}</Button></>}>
      <form id="fulfil-form" className="stack" noValidate onSubmit={submit}>
        {err && <div className="form-alert err" role="alert">{err}</div>}
        {stock.data && list.length === 0 && <p className="field-help">{t("There is nothing of this kind in stock.")}</p>}
        <Field label={t("Asset in stock")} htmlFor="fu-asset" required>
          <SelectInput id="fu-asset" data-autofocus value={assetId} placeholder={t("Choose an asset…")} options={list.map((a) => ({ value: a.id, label: `${a.tag} · ${a.name}${a.locationName ? ` · ${a.locationName}` : ""}` }))} onChange={(e) => setAssetId(e.target.value)} />
        </Field>
      </form>
    </Overlay>
  );
}

function Review({ refreshKey, onChange }: { refreshKey: number; onChange: () => void }) {
  const { can } = useAuth(); const run = useRun(); const [status, setStatus] = useState<"Pending" | "Approved" | "all">("Pending");
  const [page, setPage] = useState(1);
  const q = useQuery(() => get<Paged<AssetRequestItem>>("/api/asset-requests", { status, page, pageSize: 25 }), [status, page, refreshKey]);
  useClampPage(q.data?.total, 25, page, setPage);
  const [sel, setSel] = useState<{ item: AssetRequestItem; approve: boolean } | null>(null); const [note, setNote] = useState(""); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  const [fulfil, setFulfil] = useState<AssetRequestItem | null>(null);
  const open = (item: AssetRequestItem, approve: boolean) => { setSel({ item, approve }); setNote(""); setErr(""); };
  async function decide() {
    if (!sel) return; setBusy(true); setErr("");
    const r = await run(() => post(`/api/asset-requests/${sel.item.id}/${sel.approve ? "approve" : "reject"}`, { note: note.trim() || null }), sel.approve ? t("Request approved.") : t("Request rejected."), { silent: true });
    setBusy(false);
    if (!r.ok) { setErr(r.error); return; }
    setSel(null); q.reload(); onChange();
  }
  const cols: Column<AssetRequestItem>[] = [
    { key: "p", header: t("Person"), cell: (r) => <><b>{r.requesterName}</b><br /><small>{r.requesterEmail}</small></> },
    { key: "k", header: t("Type"), cell: (r) => t(KIND_LABEL[r.kind]) },
    { key: "w", header: t("About"), cell: (r) => <b>{what(r)}</b> },
    { key: "r", header: t("Reason"), className: "hide-sm", cell: (r) => <>{r.reason}{r.neededBy && <small className="sub">{t("needed by {date}", { date: fmtDate(r.neededBy) })}</small>}</> },
    { key: "s", header: t("Status"), cell: (r) => <StatusBadge s={r.status} /> },
    { key: "a", header: "", cell: (r) => r.status === "Pending" ? <span className="row" style={{ gap: 6 }}><Button size="sm" variant="primary" onClick={() => open(r, true)}>{t("Approve")}</Button><Button size="sm" variant="danger-outline" onClick={() => open(r, false)}>{t("Reject")}</Button></span>
      : r.status === "Approved" && r.kind === "NewAsset" && can("assets.assign") ? <Button size="sm" variant="primary" onClick={() => setFulfil(r)}>{t("Hand over")}</Button> : null },
  ];
  const rows = q.data?.data ?? [];
  return (
    <Panel title={t("Review requests")} description={t("Approving a damage or loss report updates the asset straight away. Approving a request waits for someone to hand an asset over. You can't decide your own request.")}>
      <Tabs variant="segmented" label={t("Status")} value={status} onChange={(s) => { setStatus(s); setPage(1); }} items={[{ key: "Pending", label: t("Pending") }, { key: "Approved", label: t("To hand over") }, { key: "all", label: t("All") }]} />
      {!q.loading && !q.error && rows.length === 0 ? <EmptyState title={t("Nothing to review")} description={t("No requests match.")} />
        : <DataTable label={t("Asset requests to review")} columns={cols} rows={rows} rowKey={(r) => r.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
      <ServerPager page={page} size={25} total={q.data?.total ?? 0} onPage={setPage} noun={t("requests")} />
      <Overlay open={!!sel} onClose={() => setSel(null)} side="right" title={sel?.approve ? t("Approve request") : t("Reject request")} description={sel ? `${sel.item.requesterName} · ${what(sel.item)}` : undefined}
        footer={<><Button onClick={() => setSel(null)}>{t("Cancel")}</Button><Button variant={sel?.approve ? "primary" : "danger"} disabled={busy} onClick={decide}>{busy ? t("Saving…") : sel?.approve ? t("Approve") : t("Reject")}</Button></>}>
        <div className="stack">
          {err && <div className="form-alert err" role="alert">{err}</div>}
          {sel && <p>“{sel.item.reason}”</p>}
          {sel?.approve && sel.item.kind === "ReportDamaged" && <p className="field-help">{t("The asset will be taken back from the person and sent to maintenance.")}</p>}
          {sel?.approve && sel.item.kind === "ReportLost" && <p className="field-help">{t("The asset will be marked as lost and taken off the person.")}</p>}
          <Field label={t("Note (optional)")} htmlFor="rq-note"><textarea id="rq-note" rows={3} maxLength={500} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
        </div>
      </Overlay>
      <FulfilDrawer item={fulfil} onClose={() => setFulfil(null)} onDone={() => { q.reload(); onChange(); }} />
    </Panel>
  );
}

export default function AssetRequestsPage() {
  const { can } = useAuth(); const [k, setK] = useState(0); const bump = () => setK((x) => x + 1);
  return (
    <>
      <PageHeader title={t("Asset Requests")} description={t("Ask for equipment, follow your requests, and (for approvers) review what others sent.")} />
      <div className="stack">
        <RequestForm onDone={bump} />
        <Mine refreshKey={k} onChange={bump} />
        {can("asset_requests.approve") && <Review refreshKey={k} onChange={bump} />}
      </div>
    </>
  );
}
