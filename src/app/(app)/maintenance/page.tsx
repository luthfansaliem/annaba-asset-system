"use client";

import { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Plus } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Card, Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Tabs } from "@/components/ui/tabs";
import { Checkbox } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { Pagination } from "@/components/data/pagination";
import { EmptyState } from "@/components/data/empty-state";
import { PriorityBadge, WoStatusBadge, WorkOrderDrawer } from "@/components/assets/maintenance-ui";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { AssetDetail, MaintenanceSummary, Paged, WorkOrderListItem } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useDebounced, useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { t } from "@/i18n";

type View = "active" | "open" | "inprogress" | "toclose" | "done" | "all";
const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 0 }).format(n); } catch { return `${cur} ${n}`; } };

function Tile({ label, value, tone, hint }: { label: string; value: React.ReactNode; tone?: string; hint?: string }) {
  return <Card className="stat"><div><small>{label}</small><div className={typeof value === "string" && value.length > 10 ? "v long" : "v"} style={tone ? { color: tone } : undefined}>{value}</div>{hint && <div className="lbl">{hint}</div>}</div></Card>;
}

function WorkOrders() {
  const { can } = useAuth(); const router = useRouter(); const params = useSearchParams();
  const [view, setView] = useState<View>("active"); const [mine, setMine] = useState(false); const [q, setQ] = useState(""); const dq = useDebounced(q, 250); const [page, setPage] = useState(1);
  const [add, setAdd] = useState(false); const [preset, setPreset] = useState<{ id: string; label: string } | null>(null);
  const sum = useQuery(() => get<MaintenanceSummary>("/api/work-orders/summary"), []);
  const list = useQuery(() => get<Paged<WorkOrderListItem>>("/api/work-orders", { view, mine: mine || undefined, q: dq.trim() || undefined, page, pageSize: 25 }), [view, mine, dq, page]);
  useEffect(() => setPage(1), [view, mine, dq]);
  // "New work order" from an asset's page arrives as ?new=<assetId>
  const newFor = params.get("new");
  useEffect(() => {
    if (!newFor || !can("maintenance.manage")) return;
    get<AssetDetail>(`/api/assets/${newFor}`).then((a) => { setPreset({ id: a.id, label: `${a.tag} · ${a.name}` }); setAdd(true); }, () => {});
  }, [newFor, can]);
  const rows = list.data?.data ?? []; const total = list.data?.total ?? 0; const pageCount = Math.max(1, Math.ceil(total / 25)); const s = sum.data;

  const cols: Column<WorkOrderListItem>[] = [
    { key: "n", header: t("Number"), cell: (w) => <Link href={`/maintenance/${w.id}`}><b>{w.number}</b></Link> },
    { key: "t", header: t("Work"), cell: (w) => <><Link href={`/maintenance/${w.id}`}>{w.title}</Link><small className="sub">{w.assetTag} · {w.assetName}</small></> },
    { key: "k", header: t("Type"), className: "hide-md", cell: (w) => t(w.kind === "Preventive" ? "Preventive" : "Corrective") },
    { key: "p", header: t("Priority"), cell: (w) => <PriorityBadge p={w.priority} /> },
    { key: "s", header: t("Status"), cell: (w) => <WoStatusBadge s={w.status} overdue={w.overdue} /> },
    { key: "d", header: t("Due"), className: "hide-sm", cell: (w) => (w.dueDate ? fmtDate(w.dueDate) : "—") },
    { key: "a", header: t("Assigned to"), className: "hide-md", cell: (w) => w.assignedToName ?? "—" },
  ];
  return (
    <Require perm="maintenance.read">
      <PageHeader title={t("Work Orders")} description={t("Repairs and routine upkeep, from request to completion.")}
        actions={<div className="row" style={{ gap: 8 }}>
          <Link className="btn" href="/maintenance/schedules">{t("Schedules")}</Link>
          {can("maintenance.manage") && <Button variant="primary" onClick={() => { setPreset(null); setAdd(true); }}><Plus size={16} /> {t("New work order")}</Button>}
        </div>} />
      {s && (
        <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fit,minmax(170px,1fr))", gap: 12, marginBottom: 14 }}>
          <Tile label={t("Open")} value={s.open} /><Tile label={t("In progress")} value={s.inProgress} />
          <Tile label={t("Overdue")} value={s.overdue} tone={s.overdue ? "#ef4444" : undefined} /><Tile label={t("Completed (30 days)")} value={s.completedLast30Days} />
          <Tile label={t("Average repair time")} value={s.mttrHours === null ? "—" : `${s.mttrHours} h`} hint={s.correctiveCompleted90 ? t("{n} repairs, 90 days", { n: s.correctiveCompleted90 }) : t("No repairs yet")} />
          <Tile label={t("Preventive on time")} value={s.pmCompliancePercent === null ? "—" : `${s.pmCompliancePercent}%`} hint={s.pmDue90 ? t("{n} due, 90 days", { n: s.pmDue90 }) : undefined} />
          {s.costLast90Days?.map((c) => <Tile key={c.currency} label={t("Maintenance cost ({cur}, 90 days)", { cur: c.currency })} value={money(c.total, c.currency)} />)}
        </div>
      )}
      <Panel>
        <Tabs variant="segmented" label={t("Show")} value={view} onChange={setView}
          items={[{ key: "active", label: t("Active") }, { key: "open", label: t("Not started") }, { key: "inprogress", label: t("In progress") }, { key: "toclose", label: t("To close") }, { key: "done", label: t("Finished") }, { key: "all", label: t("All") }]} />
        <div className="row" style={{ gap: 12, margin: "10px 0", flexWrap: "wrap" }}>
          <div className="fld search-f"><input aria-label={t("Search work orders")} placeholder={t("Search by number, work or asset…")} value={q} onChange={(e) => setQ(e.target.value)} /></div>
          <label className="row" style={{ gap: 8 }}><Checkbox checked={mine} onChange={(e) => setMine(e.target.checked)} /> {t("Assigned to me")}</label>
        </div>
        {!list.loading && !list.error && rows.length === 0 ? <EmptyState title={t("No work orders")} description={t("Nothing matches this view.")} />
          : <DataTable label={t("Work orders")} columns={cols} rows={rows} rowKey={(w) => w.id} loading={list.data === undefined && list.loading} error={list.error?.message ?? null} onRetry={list.reload} />}
        {total > 25 && <Pagination page={Math.min(page, pageCount)} pageCount={pageCount} onPageChange={setPage} pageSize={25} pageSizeOptions={[25]} summary={`Showing ${(page - 1) * 25 + 1}–${Math.min(page * 25, total)} of ${total} work orders`} />}
      </Panel>
      <WorkOrderDrawer open={add} presetAsset={preset} onClose={() => { setAdd(false); if (newFor) router.replace("/maintenance"); }} onDone={(id) => router.push(`/maintenance/${id}`)} />
    </Require>
  );
}
export default function WorkOrdersPage() { return <Suspense><WorkOrders /></Suspense>; }
