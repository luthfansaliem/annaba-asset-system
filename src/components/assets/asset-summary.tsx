"use client";

import { Card } from "@/components/ui/card";
import { statusLabel } from "@/components/assets/asset-status";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get } from "@/lib/api/client";
import type { AssetSummary } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

const COLORS = ["#2563eb", "#16a34a", "#f59e0b", "#8b5cf6", "#ef4444", "#14b8a6", "#64748b"];
const moneyShort = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, notation: "compact", maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${n}`; } };

function Stat({ label, value, onClick }: { label: string; value: React.ReactNode; onClick?: () => void }) {
  return <div><dd>{value}</dd><dt>{onClick ? <button type="button" className="link-btn" onClick={onClick}>{label}</button> : label}</dt></div>;
}

/** RPT-001 — the headline numbers on one line, with the status split under them. The table is what people come here for, so this stays small; the charts live on the dashboard and the analytics page. Money only appears for people who may see costs. */
export function AssetSummaryPanel({ refreshKey, onFilter }: { refreshKey: number; onFilter?: (warranty: string) => void }) {
  const q = useQuery(() => get<AssetSummary>("/api/assets/summary"), [refreshKey]);
  if (q.error) return <ErrorState message={q.error.message} onRetry={q.reload} />;
  if (!q.data) return <SkeletonRows rows={1} />;
  const s = q.data;
  return (
    <Card className="panel sum-strip">
      <dl className="sum-stats">
        <Stat label={s.archived ? `${t("Active assets")} · ${t("{n} archived", { n: s.archived })}` : t("Active assets")} value={s.total} />
        <Stat label={t("Warranty ends within 30 days")} value={s.warrantyExpiringSoon} onClick={onFilter && s.warrantyExpiringSoon > 0 ? () => onFilter("soon") : undefined} />
        <Stat label={t("Warranty expired")} value={s.warrantyExpired} onClick={onFilter && s.warrantyExpired > 0 ? () => onFilter("expired") : undefined} />
        <Stat label={t("Without a location")} value={s.withoutLocation} />
        {s.costByCurrency?.map((c) => <Stat key={c.currency} label={t("Acquisition cost ({cur})", { cur: c.currency })} value={moneyShort(c.total, c.currency)} />)}
      </dl>
      {s.total > 0 && (
        <ul className="sum-status" aria-label={t("Assets by status")}>
          {s.byStatus.map((x, i) => <li key={x.label}><i className="dot" style={{ background: COLORS[i % COLORS.length] }} />{statusLabel(x.label)} <b>{x.count}</b></li>)}
        </ul>
      )}
    </Card>
  );
}
