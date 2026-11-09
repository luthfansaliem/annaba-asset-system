"use client";

import Link from "next/link";
import { ArrowRight } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Card } from "@/components/ui/card";
import { BarList, ChartCard, ChartGrid, Columns, Kpi, KpiRow, PALETTE, money } from "@/components/charts/analytics";
import { DonutChart, DonutLegend } from "@/components/charts/donut-chart";
import { QueryBoundary } from "@/components/query-boundary";
import { EmptyState } from "@/components/data/empty-state";
import { get } from "@/lib/api/client";
import type { AnalyticsOverview } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

const STATUS: Record<string, string> = { InStock: "In stock", InUse: "In use", InMaintenance: "In maintenance", PendingDisposal: "Pending disposal", Lost: "Lost", Stolen: "Stolen", WrittenOff: "Written off", Disposed: "Disposed", Retired: "Retired" };
const more = (href: string) => <Link className="va" href={href}>{t("Open analytics")}{" "}<ArrowRight size={13} /></Link>;
const Section = ({ title, href, children }: { title: string; href: string; children: React.ReactNode }) => (
  <section style={{ marginBottom: 22 }} aria-label={title}><div className="row" style={{ justifyContent: "space-between", marginBottom: 8 }}><h2 style={{ margin: 0, fontSize: 17 }}>{title}</h2>{more(href)}</div>{children}</section>
);

/** The dashboard is about assets only: what the signed-in person holds, then a headline view of each module they may read. Full detail is on each module's analytics page. */
export default function DashboardPage() {
  const q = useQuery(() => get<AnalyticsOverview>("/api/analytics/overview"), []);
  return (
    <>
      <PageHeader title={t("Dashboard")} description={t("Your assets and how the asset programme is doing.")} />
      <QueryBoundary q={q} rows={6}>{(d) => {
        const m = d.mine; const any = d.register || d.custody || d.stocktake || d.maintenance || d.finance;
        const seg = (d.register?.byStatus ?? []).map((s, i) => ({ label: t(STATUS[s.label] ?? s.label), value: s.value, color: PALETTE[i % PALETTE.length] }));
        return (
          <>
            <KpiRow>
              <Kpi label={t("Assets with you")} value={m.holding} hint={m.holding ? t("See My Assets") : undefined} />
              <Kpi label={t("Due back within 7 days")} value={m.dueSoon} tone={m.dueSoon > 0 ? "warn" : undefined} />
              <Kpi label={t("Overdue")} value={m.overdue} tone={m.overdue > 0 ? "bad" : "good"} />
              <Kpi label={t("Receipts to confirm")} value={m.unconfirmed} tone={m.unconfirmed > 0 ? "warn" : undefined} />
              <Kpi label={t("My requests waiting")} value={m.requestsPending} />
            </KpiRow>
            {(m.holding > 0 || m.unconfirmed > 0) && <p className="field-help"><Link href="/my-assets">{t("Go to My Assets")}</Link></p>}
            {!any && <EmptyState title={t("Nothing more to show")} description={t("Your role has no organisation-wide asset data. Your own assets are above.")} />}
            {d.register && (
              <Section title={t("Register")} href="/assets/analytics">
                <KpiRow>
                  <Kpi label={t("Active assets")} value={d.register.total} />
                  <Kpi label={t("In use")} value={`${d.register.utilizationPercent}%`} />
                  <Kpi label={t("Warranty ends within 30 days")} value={d.register.warrantyWithin30} tone={d.register.warrantyWithin30 > 0 ? "warn" : undefined} />
                  {d.register.costByCurrency?.map((c) => <Kpi key={c.currency} label={t("Acquisition cost ({cur})", { cur: c.currency })} value={money(c.value, c.currency)} />)}
                </KpiRow>
                <ChartGrid>
                  <ChartCard title={t("By status")}>{seg.length ? <div className="donut-wrap"><DonutChart segments={seg} centerLabel={t("assets")} label={t("Assets by status")} /><DonutLegend segments={seg} /></div> : <p className="muted">{t("Nothing to show yet.")}</p>}</ChartCard>
                  <ChartCard title={t("By category")}><BarList label={t("Assets by category")} items={d.register.byCategory} /></ChartCard>
                </ChartGrid>
              </Section>
            )}
            {d.custody && (
              <Section title={t("Custody")} href="/assets/analytics">
                <KpiRow><Kpi label={t("Held right now")} value={d.custody.heldNow} /><Kpi label={t("Overdue returns")} value={d.custody.overdueNow} tone={d.custody.overdueNow > 0 ? "bad" : "good"} /><Kpi label={t("Requests waiting")} value={d.custody.requestsPending} tone={d.custody.requestsPending > 0 ? "warn" : undefined} /></KpiRow>
                <Card className="panel"><b>{t("Hand-overs and returns")}</b><Columns series={[{ name: t("Handed out"), color: PALETTE[0], points: d.custody.handOversPerMonth }, { name: t("Returned"), color: PALETTE[1], points: d.custody.returnsPerMonth }]} label={t("Hand-overs and returns per month")} /></Card>
              </Section>
            )}
            {d.stocktake && (
              <Section title={t("Stocktake")} href="/assets/analytics">
                <KpiRow><Kpi label={t("Counts")} value={d.stocktake.counts} hint={d.stocktake.open ? t("{n} open now", { n: d.stocktake.open }) : undefined} /><Kpi label={t("Latest accuracy")} value={d.stocktake.latestAccuracy === null ? "—" : `${d.stocktake.latestAccuracy}%`} /></KpiRow>
              </Section>
            )}
            {d.maintenance && (
              <Section title={t("Maintenance")} href="/maintenance/analytics">
                <KpiRow><Kpi label={t("Open work")} value={d.maintenance.open} /><Kpi label={t("Overdue")} value={d.maintenance.overdue} tone={d.maintenance.overdue > 0 ? "bad" : "good"} /><Kpi label={t("Planned (preventive) share")} value={`${d.maintenance.preventiveSharePercent}%`} /></KpiRow>
                <Card className="panel"><b>{t("Work raised and finished")}</b><Columns series={[{ name: t("Raised"), color: PALETTE[0], points: d.maintenance.createdPerMonth }, { name: t("Finished"), color: PALETTE[1], points: d.maintenance.completedPerMonth }]} label={t("Work raised and finished per month")} /></Card>
              </Section>
            )}
            {d.finance && (
              <Section title={t("Finance")} href="/finance/analytics">
                <KpiRow>{d.finance.currencies.map((c) => <Kpi key={c.currency} label={t("Book value ({cur})", { cur: c.currency })} value={money(c.bookValue, c.currency)} hint={`${t("Cost")} ${money(c.cost, c.currency)}`} />)}<Kpi label={t("Without a policy")} value={d.finance.noPolicy} tone={d.finance.noPolicy > 0 ? "warn" : undefined} /></KpiRow>
              </Section>
            )}
          </>
        );
      }}</QueryBoundary>
    </>
  );
}
