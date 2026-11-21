"use client";

import { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { ArrowDownToLine, ArrowLeftRight, ClipboardCheck, Plus, Send } from "lucide-react";
import { KpiRow } from "@/components/charts/analytics";
import { PageHeader } from "@/components/page-header";
import { Card, Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Tabs } from "@/components/ui/tabs";
import { SelectInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { ServerPager } from "@/components/data/list-view";
import { EmptyState } from "@/components/data/empty-state";
import { LowBadge, StockItemDrawer, StockMoveDrawer, money, qtyText, type MoveMode } from "@/components/assets/stock";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { Paged, StockItemRow, StockSummary } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useDebounced, useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

const SIZE = 50;
type View = "all" | "low" | "archived";

function Tile({ label, value, tone }: { label: string; value: React.ReactNode; tone?: string }) {
  return <Card className="stat"><div><small>{label}</small><div className="v" style={tone ? { color: tone } : undefined}>{value}</div></div></Card>;
}

/** ATK, APD, mess and cleaning supplies: what is in stock, where, and what is running low. */
function Stock() {
  const { can } = useAuth(); const params = useSearchParams();
  const [view, setView] = useState<View>(params.get("low") ? "low" : "all"); const [group, setGroup] = useState(""); const [q, setQ] = useState(""); const dq = useDebounced(q, 250); const [page, setPage] = useState(1);
  const [tick, setTick] = useState(0); const [newItem, setNewItem] = useState(false); const [move, setMove] = useState<MoveMode | null>(null);
  const sum = useQuery(() => get<StockSummary>("/api/stock/summary"), [tick]);
  const list = useQuery(() => get<Paged<StockItemRow>>("/api/stock/items", { q: dq.trim() || undefined, group: group || undefined, low: view === "low" || undefined, archived: view === "archived" || undefined, page, pageSize: SIZE }), [dq, group, view, page, tick]);
  useEffect(() => setPage(1), [dq, group, view]);
  const reload = () => setTick((n) => n + 1);
  const rows = list.data?.data ?? []; const s = sum.data; const showCost = rows.some((r) => r.value !== undefined);
  const cols: Column<StockItemRow>[] = [
    { key: "c", header: t("Item"), cell: (r) => <><Link href={`/stock/${r.id}`}><b>{r.name}</b></Link><small className="sub">{r.code} · {r.group}</small></> },
    { key: "q", header: t("On hand"), cell: (r) => <b>{qtyText(r.onHand, r.unit)}</b> },
    { key: "m", header: t("Reorder level"), className: "hide-sm", cell: (r) => qtyText(r.minQty, r.unit) },
    { key: "l", header: t("Locations"), className: "hide-md", cell: (r) => r.locations },
    ...(showCost ? [{ key: "v", header: t("Value"), className: "hide-md", cell: (r: StockItemRow) => (r.value !== undefined ? money(r.value, r.currency) : "—") }] : []),
    { key: "s", header: t("Status"), cell: (r) => <LowBadge low={r.low} /> },
  ];
  const assign = can("assets.assign");
  return (
    <Require perm="assets.read">
      <PageHeader title={t("Stock")} description={t("Stationery (ATK), protective equipment (APD), mess and cleaning supplies: what is in stock, where, and what is running low.")}
        actions={<div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
          {assign && <Button onClick={() => setMove("receive")}><ArrowDownToLine size={15} /> {t("Receive")}</Button>}
          {assign && <Button variant="primary" onClick={() => setMove("issue")}><Send size={15} /> {t("Hand out")}</Button>}
          {assign && <Button onClick={() => setMove("transfer")}><ArrowLeftRight size={15} /> {t("Move")}</Button>}
          {can("stocktake.manage") && <Button onClick={() => setMove("adjust")}><ClipboardCheck size={15} /> {t("Count correction")}</Button>}
          {can("asset_master.manage") && <Button onClick={() => setNewItem(true)}><Plus size={15} /> {t("New item")}</Button>}
          <Link className="btn" href="/reports?key=stock-usage">{t("Usage report")}</Link>
        </div>} />
      {s && (
        <KpiRow>
          <Tile label={t("Items")} value={s.items} />
          <Tile label={t("Below reorder level")} value={s.low} tone={s.low ? "#ef4444" : undefined} />
          {s.value?.map((v) => <Tile key={v.currency} label={t("Stock value ({cur})", { cur: v.currency })} value={money(v.total, v.currency)} />)}
        </KpiRow>
      )}
      <Panel>
        <Tabs variant="segmented" label={t("Show")} value={view} onChange={setView} items={[{ key: "all", label: t("All") }, { key: "low", label: t("Running low") }, { key: "archived", label: t("Archived") }]} />
        <div className="row" style={{ gap: 12, margin: "10px 0", flexWrap: "wrap" }}>
          <div className="fld search-f"><input aria-label={t("Search stock")} placeholder={t("Search by code or name…")} value={q} onChange={(e) => setQ(e.target.value)} /></div>
          <div style={{ minWidth: 180 }}><SelectInput aria-label={t("Group")} value={group} options={[{ value: "", label: t("All groups") }, ...(s?.groups ?? []).map((g) => ({ value: g, label: g }))]} onChange={(e) => setGroup(e.target.value)} /></div>
        </div>
        {!list.loading && !list.error && rows.length === 0
          ? <EmptyState title={view === "low" ? t("Nothing running low") : t("No stock items yet")} description={view === "low" ? t("Every item is at or above its reorder level.") : t("Add the ATK, APD and supplies you keep, then receive the first stock.")} />
          : <DataTable label={t("Stock items")} columns={cols} rows={rows} rowKey={(r) => r.id} loading={list.data === undefined && list.loading} error={list.error?.message ?? null} onRetry={list.reload} />}
        <ServerPager page={page} size={SIZE} total={list.data?.total ?? 0} onPage={setPage} noun={t("items")} />
      </Panel>
      <StockItemDrawer open={newItem} item={null} onClose={() => setNewItem(false)} onDone={reload} />
      <StockMoveDrawer open={move !== null} mode={move ?? "receive"} item={null} onClose={() => setMove(null)} onDone={reload} />
    </Require>
  );
}

export default function StockPage() { return <Suspense><Stock /></Suspense>; }
