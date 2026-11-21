"use client";

import { useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { ArrowDownToLine, ArrowLeft, ArrowLeftRight, ClipboardCheck, Pencil, Send } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { DataTable, type Column } from "@/components/data/data-table";
import { LowBadge, MovementBadge, StockItemDrawer, StockMoveDrawer, money, qtyText, type MoveMode } from "@/components/assets/stock";
import { Require } from "@/components/page-guard";
import { get, post } from "@/lib/api/client";
import type { StockItemDetail, StockMovementRow } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

/** One stock item: how much is where, and every movement (newest first). */
function Detail() {
  const { id } = useParams<{ id: string }>(); const { can } = useAuth(); const run = useRun();
  const [tick, setTick] = useState(0); const [edit, setEdit] = useState(false); const [move, setMove] = useState<MoveMode | null>(null); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const q = useQuery(() => get<StockItemDetail>(`/api/stock/items/${id}`), [id, tick]);
  if (q.error) return <ErrorState message={q.error.message} onRetry={q.reload} />;
  if (!q.data) return <SkeletonRows rows={6} />;
  const d = q.data; const i = d.item; const live = !i.archived; const reload = () => setTick((n) => n + 1);
  const showCost = i.avgCost !== undefined;
  const archive = () => setConfirm({
    title: i.archived ? t("Restore {name}?", { name: i.name }) : t("Archive {name}?", { name: i.name }), danger: !i.archived, confirmLabel: i.archived ? t("Restore") : t("Archive"),
    body: <>{i.archived ? t("It can be received and handed out again.") : t("It leaves the stock list. Only an item with nothing left can be archived; its history stays.")}</>,
    onConfirm: async () => { if ((await run(() => post(`/api/stock/items/${i.id}/${i.archived ? "restore" : "archive"}`), i.archived ? t("Item restored.") : t("Item archived."))).ok) reload(); },
  });
  const cols: Column<StockMovementRow>[] = [
    { key: "t", header: t("When"), cell: (m) => <>{fmtDateTime(m.ts)}<small className="sub">{m.actorLabel}</small></> },
    { key: "k", header: t("Movement"), cell: (m) => <MovementBadge kind={m.kind} /> },
    { key: "q", header: t("Quantity"), cell: (m) => <b style={{ color: m.qty < 0 ? "var(--red-ink, #b91c1c)" : undefined }}>{m.qty > 0 ? "+" : ""}{qtyText(m.qty)}</b> },
    { key: "l", header: t("Location"), className: "hide-sm", cell: (m) => <>{m.locationName}<small className="sub">{t("Left: {n}", { n: qtyText(m.balanceAfter, i.unit) })}</small></> },
    { key: "w", header: t("To / reference"), className: "hide-sm", cell: (m) => [m.issuedToName, m.costCenterName, m.reference].filter(Boolean).join(" · ") || "—" },
    { key: "n", header: t("Note"), className: "hide-md", cell: (m) => m.note ?? "—" },
    ...(showCost ? [{ key: "c", header: t("Value"), className: "hide-md", cell: (m: StockMovementRow) => (m.cost !== undefined ? money(m.cost, i.currency) : "—") }] : []),
  ];
  return (
    <Require perm="assets.read">
      <p><Link href="/stock" className="link-btn"><ArrowLeft size={14} /> {t("Back to stock")}</Link></p>
      <PageHeader title={i.name} description={`${i.code} · ${i.group} · ${i.unit}`}
        actions={<div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
          <LowBadge low={i.low} />
          {can("assets.assign") && live && <Button onClick={() => setMove("receive")}><ArrowDownToLine size={15} /> {t("Receive")}</Button>}
          {can("assets.assign") && live && <Button variant="primary" onClick={() => setMove("issue")}><Send size={15} /> {t("Hand out")}</Button>}
          {can("assets.assign") && live && <Button onClick={() => setMove("transfer")}><ArrowLeftRight size={15} /> {t("Move")}</Button>}
          {can("stocktake.manage") && live && <Button onClick={() => setMove("adjust")}><ClipboardCheck size={15} /> {t("Count correction")}</Button>}
          {can("asset_master.manage") && live && <Button onClick={() => setEdit(true)}><Pencil size={15} /> {t("Edit")}</Button>}
          {can("asset_master.manage") && <span style={{ marginLeft: "auto" }}><Button variant={i.archived ? undefined : "danger-outline"} onClick={archive}>{i.archived ? t("Restore") : t("Archive")}</Button></span>}
        </div>} />
      <div className="stack">
        <Panel title={t("Stock now")} description={t("Reorder level {min}. Below it, the people who hand out stock are told once.", { min: qtyText(i.minQty, i.unit) })}>
          <p style={{ margin: "0 0 10px" }}><b style={{ fontSize: 22 }}>{qtyText(i.onHand, i.unit)}</b>{showCost && i.value !== undefined && <small className="sub" style={{ display: "block" }}>{t("Value {v} · average {a} per {unit}", { v: money(i.value, i.currency), a: money(i.avgCost ?? 0, i.currency), unit: i.unit })}</small>}</p>
          {d.balances.length === 0 ? <p className="muted">{t("Nothing in stock at any location.")}</p>
            : <ul className="mini-list">{d.balances.map((b) => <li key={b.locationId}><div><strong>{b.locationName}</strong></div><b>{qtyText(b.qty, i.unit)}</b></li>)}</ul>}
          {d.notes && <p style={{ marginTop: 12 }}>{d.notes}</p>}
        </Panel>
        <Panel title={t("Stock history")} description={t("Every receipt, hand-out, move and correction, newest first. Movements can't be edited; a mistake is put right with a new one.")}>
          <DataTable label={t("Movements")} columns={cols} rows={d.movements} rowKey={(m) => m.id} emptyMessage={t("No movements yet.")} />
        </Panel>
      </div>
      <StockItemDrawer open={edit} item={i} notes={d.notes} onClose={() => setEdit(false)} onDone={reload} />
      <StockMoveDrawer open={move !== null} mode={move ?? "receive"} item={i} onClose={() => setMove(null)} onDone={reload} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Require>
  );
}
export default function StockItemPage() { return <Detail />; }
