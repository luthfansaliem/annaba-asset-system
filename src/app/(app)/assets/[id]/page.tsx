"use client";

import { useShowMore } from "@/lib/list-view";
import { ShowMore } from "@/components/data/list-view";
import { useState } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { ArrowLeft, ArrowLeftRight, Copy, Repeat, Pencil, Plus, Printer, Undo2, UserPlus, Wrench } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Tabs } from "@/components/ui/tabs";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { EmptyState } from "@/components/data/empty-state";
import { AssetFormDrawer } from "@/components/assets/asset-form-drawer";
import { AssetStatusBadge } from "@/components/assets/asset-status";
import { CheckInDrawer, CheckOutDrawer, CustodyPanel, StatusDrawer, TransferDrawer } from "@/components/assets/custody";
import { DisposalDrawer, FinancePanel } from "@/components/assets/finance-panel";
import { FilesPanel } from "@/components/assets/files-panel";
import { IdentifiersPanel } from "@/components/assets/rfid";
import { MeterPanel, RenewalsPanel } from "@/components/assets/vehicle";
import { FuelPanel } from "@/components/assets/fuel";
import { Require } from "@/components/page-guard";
import { get, post } from "@/lib/api/client";
import type { AssetCategory, AssetDetail, AssetEventItem, AssetListItem, CustomFieldDef, Paged } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const EVENT: Record<string, string> = {
  created: "Registered", updated: "Updated", archived: "Archived", restored: "Restored", checked_out: "Handed out", checked_in: "Taken back", status_changed: "Status changed", transferred: "Transferred", receipt_confirmed: "Receipt confirmed", tag_paired: "RFID tag paired", tag_retired: "RFID tag retired",
  meter_read: "Meter reading", meter_replaced: "Meter replaced", document_added: "Document added", document_updated: "Document updated", document_renewed: "Document renewed", document_removed: "Document removed",
  fuel_added: "Fuel logged", fuel_voided: "Fuel entry voided",
};
const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${n}`; } };

/** Label/value pairs in the same two-column grid the audit detail uses. */
function Pairs({ rows }: { rows: [string, React.ReactNode][] }) {
  return <div className="kv wide">{rows.map(([k, v]) => <span key={k} style={{ display: "contents" }}><span>{k}</span><b>{v ?? "—"}</b></span>)}</div>;
}

/** The parts and components that belong to this asset (PRD AST-008). */
function PartsPanel({ asset, refreshKey, onAdd }: { asset: AssetDetail; refreshKey: number; onAdd?: () => void }) {
  const parts = useQuery(() => get<Paged<AssetListItem>>("/api/assets", { parentId: asset.id, pageSize: 100, sort: "tag" }), [asset.id, refreshKey]);
  return (
    <Panel title={t("Parts")} description={t("Components and accessories that belong to this asset.")} actions={onAdd ? <Button size="sm" onClick={onAdd}><Plus size={14} /> {t("Add part")}</Button> : undefined}>
      {parts.error ? <ErrorState message={parts.error.message} onRetry={parts.reload} /> : !parts.data ? <SkeletonRows rows={2} />
        : parts.data.data.length === 0 ? <p className="muted">{t("No parts yet.")}</p>
        : <ul className="plain-list">{parts.data.data.map((p) => <li key={p.id}><Link href={`/assets/${p.id}`}><b>{p.tag}</b> {p.name}</Link> <AssetStatusBadge status={p.status} archived={p.archived} /></li>)}</ul>}
    </Panel>
  );
}

type Tab = "overview" | "custody" | "upkeep" | "files" | "finance" | "history";

function Detail() {
  const { id } = useParams<{ id: string }>(); const { can } = useAuth(); const run = useRun(); const router = useRouter();
  const [tab, setTab] = useState<Tab>("overview"); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null); const [k, setK] = useState(0);
  const [dlg, setDlg] = useState<null | "edit" | "out" | "in" | "status" | "disposal" | "copy" | "part" | "transfer">(null);
  const a = useQuery(() => get<AssetDetail>(`/api/assets/${id}`), [id]);
  const cats = useQuery(() => (can("asset_master.read") ? get<AssetCategory[]>("/api/asset-categories") : Promise.resolve([] as AssetCategory[])), []);
  const ev = useQuery(() => get<AssetEventItem[]>(`/api/assets/${id}/events`), [id, a.data?.version]);
  const more = useShowMore(ev.data, 20);

  if (a.error) return <ErrorState message={a.error.message} onRetry={a.reload} />;
  if (!a.data) return <SkeletonRows rows={6} />;
  const x = a.data; const held = !!x.holderUserId; const live = !x.archived;
  const reload = () => { a.reload(); setK((n) => n + 1); };
  const defs: CustomFieldDef[] = cats.data?.find((c) => c.id === x.categoryId)?.customFields ?? []; // labels come from the category; fall back to the key
  const canHandOut = can("assets.assign") && live && !held && (x.status === "InStock" || x.status === "InUse");
  const archive = () => setConfirm({
    title: t("Archive {name}?", { name: x.name }), danger: true, confirmLabel: t("Archive"), reasonLabel: t("Reason (required)"), reasonMin: 3,
    body: <>{t("It leaves the active register but its history stays. You can restore it later.")}</>,
    onConfirm: async (reason) => { if ((await run(() => post(`/api/assets/${x.id}/archive`, { reason }), t("Asset archived."))).ok) reload(); },
  });
  const restore = async () => { if ((await run(() => post(`/api/assets/${x.id}/restore`), t("Asset restored."))).ok) reload(); };

  return (
    <Require perm="assets.read">
      <p><Link href="/assets" className="link-btn"><ArrowLeft size={14} /> {t("Back to register")}</Link></p>
      {x.photoId && <img src={`/api/files/${x.photoId}`} alt="" style={{ width: 72, height: 72, objectFit: "cover", borderRadius: 10, float: "left", marginRight: 14 }} />}
      <PageHeader title={x.name} description={`${x.tag} · ${x.categoryName}`}
        actions={<div className="row" style={{ gap: 8, flex: "1 1 100%" }}>
          <AssetStatusBadge status={x.status} archived={x.archived} />
          {canHandOut && <Button variant="primary" onClick={() => setDlg("out")}><UserPlus size={15} /> {t("Check out")}</Button>}
          {can("assets.assign") && live && held && <Button onClick={() => setDlg("transfer")}><Repeat size={15} /> {t("Transfer")}</Button>}
          {can("assets.assign") && live && held && <Button variant="primary" onClick={() => setDlg("in")}><Undo2 size={15} /> {t("Check in")}</Button>}
          {can("disposal.request") && live && !held && x.status === "PendingDisposal" && <Button variant="danger-outline" onClick={() => setDlg("disposal")}>{t("Request disposal")}</Button>}
          {can("assets.update") && live && <Button onClick={() => setDlg("status")}><ArrowLeftRight size={15} /> {t("Change status")}</Button>}
          {can("maintenance.manage") && live && <Link href={`/maintenance?new=${x.id}`}><Button><Wrench size={15} /> {t("New work order")}</Button></Link>}
          <Link href={`/assets/labels?ids=${x.id}`}><Button><Printer size={15} /> {t("Print label")}</Button></Link>
          {can("assets.create") && live && <Button onClick={() => setDlg("copy")}><Copy size={15} /> {t("Duplicate")}</Button>}
          {can("assets.update") && live && <Button onClick={() => setDlg("edit")}><Pencil size={15} /> {t("Edit")}</Button>}
          {can("assets.delete") && <span style={{ marginLeft: "auto" }}>{x.archived ? <Button onClick={restore}>{t("Restore")}</Button> : <Button variant="danger-outline" onClick={archive}>{t("Archive")}</Button>}</span>}
        </div>} />
      <Tabs variant="segmented" label={t("Asset sections")} value={tab} onChange={setTab} items={[{ key: "overview", label: t("Overview") }, { key: "custody", label: t("Custody") }, { key: "upkeep" as Tab, label: t("Meter & documents") }, { key: "files" as Tab, label: t("Files") }, ...(can("finance.read") ? [{ key: "finance" as Tab, label: t("Finance") }] : []), { key: "history", label: t("History") }]} />
      {tab === "overview" && (
        <div className="stack">
          <Panel title={t("Details")}>
            <Pairs rows={[
              [t("Tag"), x.tag], [t("Category"), x.categoryName], [t("Serial number"), x.serialNo], [t("Status"), <AssetStatusBadge key="s" status={x.status} archived={x.archived} />],
              [t("Held by"), x.holderName], [t("Vendor"), x.vendorName], [t("Model"), x.modelName],
              [t("Part of"), x.parentAssetId ? <Link key="p" href={`/assets/${x.parentAssetId}`}>{x.parentTag} {x.parentName}</Link> : null], [t("Location"), x.locationName], [t("Cost center"), x.costCenterName], [t("Acquisition date"), fmtDate(x.acquisitionDate)], [t("Warranty until"), fmtDate(x.warrantyUntil)],
              ...(x.acquisitionCost !== undefined ? [[t("Acquisition cost"), money(x.acquisitionCost, x.currency)] as [string, React.ReactNode]] : []),
              [t("Last updated"), fmtDateTime(x.updatedAt)],
            ]} />
            {x.notes && <p style={{ marginTop: 12 }}>{x.notes}</p>}
          </Panel>
          <IdentifiersPanel asset={x} canEdit={can("assets.update") && live} refreshKey={k} />
          {(x.childCount ?? 0) > 0 || (can("assets.create") && live) ? <PartsPanel asset={x} refreshKey={k} onAdd={can("assets.create") && live ? () => setDlg("part") : undefined} /> : null}
          {Object.keys(x.customFields).length > 0 && (
            <Panel title={t("Category details")}>
              <Pairs rows={Object.entries(x.customFields).map(([key, v]): [string, React.ReactNode] => [defs.find((d) => d.key === key)?.label ?? key.replace(/_/g, " "), typeof v === "boolean" ? (v ? t("Yes") : t("No")) : String(v)])} />
            </Panel>
          )}
        </div>
      )}
      {tab === "custody" && <CustodyPanel asset={x} refreshKey={k} />}
      {tab === "upkeep" && (
        <div className="stack">
          <RenewalsPanel assetId={x.id} assetLabel={`${x.tag} · ${x.name}`} canEdit={can("assets.update") && live} refreshKey={k} onChanged={() => ev.reload()} />
          <MeterPanel assetId={x.id} archived={x.archived} refreshKey={k} onChanged={() => ev.reload()} />
          <FuelPanel assetId={x.id} refreshKey={k} hideWhenEmpty onChanged={() => ev.reload()} />
        </div>
      )}
      {tab === "files" && <FilesPanel asset={x} onChanged={reload} />}
      {tab === "finance" && can("finance.read") && <FinancePanel asset={x} refreshKey={k} onChanged={reload} />}
      {tab === "history" && (
        <Panel title={t("History")} description={t("Everything that happened to this asset, newest first.")}>
          {ev.error ? <ErrorState message={ev.error.message} onRetry={ev.reload} /> : !ev.data ? <SkeletonRows rows={4} /> : ev.data.length === 0
            ? <EmptyState title={t("No history yet")} description="" />
            : <><ol className="timeline">{more.shown.map((e) => (
                <li key={e.id}><b>{t(EVENT[e.type] ?? e.type)}</b>{e.toStatus && e.fromStatus ? ` · ${e.fromStatus} → ${e.toStatus}` : ""}
                  <small className="sub">{e.actor} · {fmtDateTime(e.ts)}{e.reason ? ` · ${e.reason}` : ""}</small></li>))}</ol><ShowMore more={more} /></>}
        </Panel>
      )}
      <AssetFormDrawer open={dlg === "edit"} onClose={() => setDlg(null)} asset={x} onDone={reload} />
      <AssetFormDrawer open={dlg === "copy"} onClose={() => setDlg(null)} template={x} onDone={(n) => router.push(`/assets/${n.id}`)} />
      <AssetFormDrawer open={dlg === "part"} onClose={() => setDlg(null)} parent={{ id: x.id, tag: x.tag, name: x.name }} onDone={() => { setTab("overview"); reload(); }} />
      <CheckOutDrawer open={dlg === "out"} onClose={() => setDlg(null)} asset={x} onDone={reload} />
      <TransferDrawer open={dlg === "transfer"} onClose={() => setDlg(null)} asset={x} onDone={reload} />
      <CheckInDrawer open={dlg === "in"} onClose={() => setDlg(null)} asset={x} onDone={reload} />
      <DisposalDrawer open={dlg === "disposal"} onClose={() => setDlg(null)} asset={x} onDone={reload} />
      <StatusDrawer open={dlg === "status"} onClose={() => setDlg(null)} asset={x} onDone={reload} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Require>
  );
}
export default function AssetDetailPage() { return <Detail />; }
