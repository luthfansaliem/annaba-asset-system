"use client";

import Link from "next/link";
import { Card } from "@/components/ui/card";
import { DonutChart, DonutLegend, type DonutSegment } from "@/components/charts/donut-chart";
import { BarList, ChartCard, ChartGrid, Columns, Gauge, Kpi, KpiRow, NoData, PALETTE, Trendline, TrendColumns, compact, money, moneyShort } from "@/components/charts/analytics";
import { QueryBoundary } from "@/components/query-boundary";
import { get } from "@/lib/api/client";
import type { CustodyAnalytics, FinanceAnalytics, MaintenanceAnalytics, RegisterAnalytics, StocktakeAnalytics } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

const STATUS: Record<string, string> = { InStock: "In stock", InUse: "In use", InMaintenance: "In maintenance", PendingDisposal: "Pending disposal", Lost: "Lost", Stolen: "Stolen", WrittenOff: "Written off", Disposed: "Disposed", Retired: "Retired" };
const tr = (s: string) => t(STATUS[s] ?? s.replace(/([a-z])([A-Z])/g, "$1 $2"));
const donut = (rows: { label: string; value: number }[], map: (s: string) => string = tr): DonutSegment[] => rows.filter((r) => r.value > 0).map((r, i) => ({ label: map(r.label), value: r.value, color: PALETTE[i % PALETTE.length] }));
const pct = (n: number | null | undefined) => (n === null || n === undefined ? "—" : `${n}%`);
const days = (n: number | null | undefined) => (n === null || n === undefined ? "—" : t("{n} days", { n }));

function DonutCard({ title, subtitle, rows, center, map }: { title: string; subtitle?: string; rows: { label: string; value: number }[]; center: string; map?: (s: string) => string }) {
  const seg = donut(rows, map);
  return <ChartCard title={title} subtitle={subtitle}>{seg.length === 0 ? <NoData /> : <div className="donut-wrap"><DonutChart segments={seg} centerLabel={center} label={title} /><DonutLegend segments={seg} /></div>}</ChartCard>;
}

// ───────── register ─────────
export function RegisterView({ d }: { d: RegisterAnalytics }) {
  return (
    <>
      <KpiRow>
        <Kpi label={t("Active assets")} value={d.total} hint={d.archived ? t("{n} archived", { n: d.archived }) : undefined} />
        <Kpi label={t("In use")} value={pct(d.utilizationPercent)} hint={t("of assets that can be used")} />
        <Kpi label={t("Warranty ends within 30 days")} value={d.warrantyWithin30} tone={d.warrantyWithin30 > 0 ? "warn" : undefined} hint={t("{n} within 90 days", { n: d.warrantyWithin90 })} />
        <Kpi label={t("Warranty expired")} value={d.warrantyExpired} tone={d.warrantyExpired > 0 ? "bad" : undefined} hint={t("{n} without a warranty date", { n: d.withoutWarranty })} />
        {d.costByCurrency?.map((c) => <Kpi key={c.currency} label={t("Acquisition cost ({cur})", { cur: c.currency })} value={moneyShort(c.value, c.currency)} />)}
      </KpiRow>
      <ChartGrid>
        <DonutCard title={t("By status")} rows={d.byStatus} center={t("assets")} />
        <ChartCard title={t("By category")}><BarList label={t("Assets by category")} items={d.byCategory} /></ChartCard>
        <ChartCard title={t("By location")}><BarList label={t("Assets by location")} items={d.byLocation.map((x) => ({ ...x, label: x.label === "No location" ? t("No location") : x.label }))} /></ChartCard>
        <ChartCard title={t("Age of the fleet")} subtitle={t("From the acquisition date")}><BarList label={t("Assets by age")} items={d.byAge.map((x) => ({ ...x, label: t(x.label) }))} /></ChartCard>
      </ChartGrid>
      <ChartGrid>
        <ChartCard title={t("Assets added per month")} subtitle={t("Last 12 months")}><Columns series={[{ name: t("Added"), color: PALETTE[0], points: d.addedPerMonth }]} label={t("Assets added per month")} /></ChartCard>
        {d.costByCategory && d.costByCategory.length > 0 && <ChartCard title={t("Cost by category")} subtitle={t("Largest currency")}><BarList label={t("Cost by category")} items={d.costByCategory} format={compact} /></ChartCard>}
        <ChartCard title={t("Top vendors")}><BarList label={t("Assets by vendor")} items={d.topVendors} /></ChartCard>
        <ChartCard title={t("Top models")}><BarList label={t("Assets by model")} items={d.topModels} /></ChartCard>
      </ChartGrid>
    </>
  );
}
export const RegisterAnalyticsPanel = () => { const q = useQuery(() => get<RegisterAnalytics>("/api/analytics/register"), []); return <QueryBoundary q={q}>{(d) => <RegisterView d={d} />}</QueryBoundary>; };

// ───────── custody ─────────
export function CustodyView({ d }: { d: CustodyAnalytics }) {
  return (
    <>
      <KpiRow>
        <Kpi label={t("Held right now")} value={d.heldNow} />
        <Kpi label={t("Overdue returns")} value={d.overdueNow} tone={d.overdueNow > 0 ? "bad" : "good"} hint={t("{n} due within 7 days", { n: d.dueIn7Days })} />
        <Kpi label={t("Average time held")} value={days(d.avgHoldingDays)} hint={t("Returned in the last 12 months")} />
        <Kpi label={t("Receipts not confirmed")} value={d.receiptsUnconfirmed} tone={d.receiptsUnconfirmed > 0 ? "warn" : undefined} />
        <Kpi label={t("Requests waiting")} value={d.requestsPending} tone={d.requestsPending > 0 ? "warn" : undefined} hint={d.avgDecisionHours === null ? undefined : t("Decided in {n} h on average", { n: d.avgDecisionHours })} />
      </KpiRow>
      <ChartGrid>
        <ChartCard title={t("Hand-overs and returns")} subtitle={t("Last 12 months")}><Columns series={[{ name: t("Handed out"), color: PALETTE[0], points: d.handOversPerMonth }, { name: t("Returned"), color: PALETTE[1], points: d.returnsPerMonth }]} label={t("Hand-overs and returns per month")} /></ChartCard>
        <ChartCard title={t("Transfers between people")} subtitle={t("Last 12 months")}><Columns series={[{ name: t("Transfers"), color: PALETTE[3], points: d.transfersPerMonth }]} label={t("Transfers per month")} /></ChartCard>
        <ChartCard title={t("Requests per month")}><Columns series={[{ name: t("Requests"), color: PALETTE[2], points: d.requestsPerMonth }]} label={t("Requests per month")} /></ChartCard>
        <DonutCard title={t("Condition when returned")} rows={d.returnCondition} center={t("returns")} />
        <DonutCard title={t("Requests by outcome")} rows={d.requestsByStatus} center={t("requests")} />
        <ChartCard title={t("Who holds the most")}><BarList label={t("Assets per person")} items={d.topHolders} /></ChartCard>
      </ChartGrid>
    </>
  );
}
export const CustodyAnalyticsPanel = () => { const q = useQuery(() => get<CustodyAnalytics>("/api/analytics/custody"), []); return <QueryBoundary q={q}>{(d) => <CustodyView d={d} />}</QueryBoundary>; };

// ───────── stocktake ─────────
export function StocktakeView({ d }: { d: StocktakeAnalytics }) {
  return (
    <>
      <KpiRow>
        <Kpi label={t("Counts")} value={d.counts} hint={d.open ? t("{n} open now", { n: d.open }) : undefined} />
        <Kpi label={t("Latest accuracy")} value={pct(d.latestAccuracy)} tone={d.latestAccuracy === null ? undefined : d.latestAccuracy >= 95 ? "good" : d.latestAccuracy >= 80 ? "warn" : "bad"} hint={t("Found out of expected")} />
        <Kpi label={t("Average accuracy")} value={pct(d.avgAccuracy)} />
        <Kpi label={t("Time to close a count")} value={days(d.avgDaysToClose)} />
      </KpiRow>
      {d.openProgressPercent !== null && <Card className="panel" style={{ marginBottom: 12 }}><b>{t("Open count progress")}: {d.openProgressPercent}%</b><Gauge percent={d.openProgressPercent} label={t("Open count progress")} /></Card>}
      <ChartGrid>
        <ChartCard title={t("Accuracy per count")} subtitle={t("Oldest to newest, last 12 counts")}><Trendline points={d.accuracyPerCount.map((p) => ({ label: p.label, value: p.value }))} label={t("Accuracy per count")} format={(n) => `${n}%`} noDates /></ChartCard>
        <ChartCard title={t("Differences found")} subtitle={t("Across the last 12 closed counts")}><BarList label={t("Differences found")} items={d.differences.map((x) => ({ ...x, label: t(x.label) }))} colors={["#ef4444", "#f59e0b", "#8b5cf6", "#64748b"]} /></ChartCard>
        <DonutCard title={t("How differences were settled")} rows={d.resolutions} center={t("settled")} />
      </ChartGrid>
    </>
  );
}
export const StocktakeAnalyticsPanel = () => { const q = useQuery(() => get<StocktakeAnalytics>("/api/analytics/stocktake"), []); return <QueryBoundary q={q}>{(d) => <StocktakeView d={d} />}</QueryBoundary>; };

// ───────── maintenance ─────────
export function MaintenanceView({ d }: { d: MaintenanceAnalytics }) {
  return (
    <>
      <KpiRow>
        <Kpi label={t("Open work")} value={d.open} />
        <Kpi label={t("Overdue")} value={d.overdue} tone={d.overdue > 0 ? "bad" : "good"} />
        <Kpi label={t("Average time to finish")} value={days(d.avgDaysToComplete)} hint={t("Finished in the last 12 months")} />
        <Kpi label={t("Planned (preventive) share")} value={pct(d.preventiveSharePercent)} hint={t("Of work raised in 12 months")} />
        <Kpi label={t("Active schedules")} value={d.activeSchedules} hint={t("{n} due within 30 days", { n: d.schedulesDueIn30Days })} />
      </KpiRow>
      <ChartGrid>
        <ChartCard title={t("Work raised and finished")} subtitle={t("Last 12 months")}><Columns series={[{ name: t("Raised"), color: PALETTE[0], points: d.createdPerMonth }, { name: t("Finished"), color: PALETTE[1], points: d.completedPerMonth }]} label={t("Work raised and finished per month")} /></ChartCard>
        <DonutCard title={t("By status")} rows={d.byStatus} center={t("orders")} />
        <DonutCard title={t("Open work by priority")} rows={d.byPriority} center={t("open")} />
        <ChartCard title={t("Assets needing the most work")} subtitle={t("Last 12 months")}><BarList label={t("Work orders per asset")} items={d.topAssets} /></ChartCard>
        {d.costPerMonth && <ChartCard title={t("Maintenance cost per month")}><TrendColumns trends={d.costPerMonth} label={t("Maintenance cost per month")} format={compact} /></ChartCard>}
        {d.costByKind && d.costByKind.length > 0 && <ChartCard title={t("Cost by kind")} subtitle={t("Largest currency")}><BarList label={t("Cost by kind")} items={d.costByKind} format={compact} /></ChartCard>}
      </ChartGrid>
    </>
  );
}
export const MaintenanceAnalyticsPanel = () => { const q = useQuery(() => get<MaintenanceAnalytics>("/api/analytics/maintenance"), []); return <QueryBoundary q={q}>{(d) => <MaintenanceView d={d} />}</QueryBoundary>; };

// ───────── finance ─────────
export function FinanceView({ d }: { d: FinanceAnalytics }) {
  return (
    <>
      <KpiRow>
        <Kpi label={t("Depreciating assets")} value={d.depreciating} />
        <Kpi label={t("Without a policy")} value={d.noPolicy} tone={d.noPolicy > 0 ? "warn" : undefined} hint={t("Cost is above the threshold")} />
        <Kpi label={t("Below threshold")} value={d.belowThreshold} />
        <Kpi label={t("Months open / closed")} value={`${d.openMonths} / ${d.closedMonths}`} />
        <Kpi label={t("Corrections")} value={d.corrections} hint={d.correctionTotals.map((c) => money(c.value, c.currency)).join(" · ") || undefined} />
        {d.currencies.map((c) => <Kpi key={c.currency} label={t("Book value ({cur})", { cur: c.currency })} value={moneyShort(c.bookValue, c.currency)} hint={`${t("Cost")} ${moneyShort(c.cost, c.currency)} · ${t("Accumulated")} ${moneyShort(c.accumulated, c.currency)}`} />)}
      </KpiRow>
      {d.currencies.map((c) => (
        <ChartGrid key={c.currency}>
          <ChartCard title={`${t("Depreciation per month")} (${c.currency})`} subtitle={t("Last 12 months, corrections included")}><Columns series={[{ name: t("Depreciation"), color: PALETTE[3], points: c.depreciationPerMonth }]} label={`${t("Depreciation per month")} (${c.currency})`} format={compact} /></ChartCard>
          <ChartCard title={`${t("Book value")} (${c.currency})`} subtitle={t("Last 12 months")}><Trendline points={c.bookValueTrend} label={`${t("Book value")} (${c.currency})`} format={compact} /></ChartCard>
        </ChartGrid>
      ))}
      <ChartGrid>
        <ChartCard title={t("Book value by category")} subtitle={t("Largest currency")}><BarList label={t("Book value by category")} items={d.bookValueByCategory} format={compact} /></ChartCard>
        <DonutCard title={t("Disposals")} rows={d.disposals} center={t("requests")} />
        <ChartCard title={t("Gain or loss on disposals")} subtitle={t("Last 12 months")}><TrendColumns trends={d.gainLossPerMonth} label={t("Gain or loss on disposals")} format={compact} /></ChartCard>
      </ChartGrid>
      <p className="field-help"><Link href="/finance/depreciation">{t("Open depreciation")}</Link></p>
    </>
  );
}
export const FinanceAnalyticsPanel = () => { const q = useQuery(() => get<FinanceAnalytics>("/api/analytics/finance"), []); return <QueryBoundary q={q}>{(d) => <FinanceView d={d} />}</QueryBoundary>; };
