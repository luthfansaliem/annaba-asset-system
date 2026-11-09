"use client";

import { Card } from "@/components/ui/card";
import { DonutChart, DonutLegend, type DonutSegment } from "@/components/charts/donut-chart";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get } from "@/lib/api/client";
import type { AssetSummary } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

const COLORS = ["#2563eb", "#16a34a", "#f59e0b", "#8b5cf6", "#ef4444", "#14b8a6", "#64748b"];
const STATUS_LABEL: Record<string, string> = { InStock: "In stock", InUse: "In use", InMaintenance: "In maintenance", Retired: "Retired" };
const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 0 }).format(n); } catch { return `${cur} ${n}`; } };

function Tile({ label, value, hint }: { label: string; value: React.ReactNode; hint?: string }) {
  return <Card className="stat"><div><small>{label}</small><div className="v">{value}</div>{hint && <div className="lbl">{hint}</div>}</div></Card>;
}

/** RPT-001 — headline numbers and the status split. Every figure comes from the live register; money only appears for people who may see costs. */
export function AssetSummaryPanel({ refreshKey }: { refreshKey: number }) {
  const q = useQuery(() => get<AssetSummary>("/api/assets/summary"), [refreshKey]);
  if (q.error) return <ErrorState message={q.error.message} onRetry={q.reload} />;
  if (!q.data) return <SkeletonRows rows={2} />;
  const s = q.data;
  const segments: DonutSegment[] = s.byStatus.map((x, i) => ({ label: t(STATUS_LABEL[x.label] ?? x.label), value: x.count, color: COLORS[i % COLORS.length] }));
  return (
    <div className="stack" style={{ marginBottom: 14 }}>
      <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fit,minmax(190px,1fr))", gap: 12 }}>
        <Tile label={t("Active assets")} value={s.total} hint={s.archived ? t("{n} archived", { n: s.archived }) : undefined} />
        <Tile label={t("Warranty ends within 30 days")} value={s.warrantyExpiringSoon} />
        <Tile label={t("Warranty expired")} value={s.warrantyExpired} />
        <Tile label={t("Without a location")} value={s.withoutLocation} />
        {s.costByCurrency?.map((c) => <Tile key={c.currency} label={t("Acquisition cost ({cur})", { cur: c.currency })} value={money(c.total, c.currency)} />)}
      </div>
      {s.total > 0 && (
        <Card className="panel"><div className="row" style={{ gap: 24, flexWrap: "wrap", alignItems: "center" }}>
          <DonutChart segments={segments} centerLabel={t("assets")} label={t("Assets by status")} />
          <DonutLegend segments={segments} />
          {s.byCategory.length > 0 && <ul className="donut-legend" aria-label={t("Top categories")}>{s.byCategory.slice(0, 5).map((c) => <li key={c.label}>{c.label}<b>{c.count}</b></li>)}</ul>}
        </div></Card>
      )}
    </div>
  );
}
