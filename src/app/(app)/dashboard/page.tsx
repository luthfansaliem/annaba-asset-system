"use client";

import Link from "next/link";
import { ArrowRight } from "lucide-react";
import { GreetingHero, type HeroHighlight } from "@/components/greeting-hero";
import { BarList, ChartCard, ChartGrid, Kpi, KpiRow, PALETTE, moneyShort } from "@/components/charts/analytics";
import { DonutChart, DonutLegend } from "@/components/charts/donut-chart";
import { QueryBoundary } from "@/components/query-boundary";
import { EmptyState } from "@/components/data/empty-state";
import { get } from "@/lib/api/client";
import type { AnalyticsOverview } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

/** "1 receipt" / "3 receipts" in English; Indonesian uses the same text for both. */
const pl = (n: number, one: string, many: string) => t(n === 1 ? one : many, { n });
const STATUS: Record<string, string> = { InStock: "In stock", InUse: "In use", InMaintenance: "In maintenance", PendingDisposal: "Pending disposal", Lost: "Lost", Stolen: "Stolen", WrittenOff: "Written off", Disposed: "Disposed", Retired: "Retired" };
const more = (href: string) => <Link href={href} style={{ display: "inline-flex", alignItems: "center", gap: 4, color: "var(--blue-ink)", fontWeight: 700, fontSize: 12, whiteSpace: "nowrap" }}>{t("Open analytics")}{" "}<ArrowRight size={13} /></Link>;
const Section = ({ title, href, children }: { title: string; href: string; children: React.ReactNode }) => (
  <section style={{ marginBottom: 22 }} aria-label={title}><div style={{ display: "flex", alignItems: "baseline", justifyContent: "space-between", gap: 12, marginBottom: 8 }}><h2 style={{ margin: 0, fontSize: 17 }}>{title}</h2>{more(href)}</div>{children}</section>
);

/** The dashboard is about assets only: what the signed-in person holds, then a headline view of each module they may read. Full detail is on each module's analytics page. */
export default function DashboardPage() {
  const { user } = useAuth();
  const q = useQuery(() => get<AnalyticsOverview>("/api/analytics/overview"), []);
  const first = user?.name.split(" ")[0] ?? "";
  // what needs attention, from the same numbers the cards below show
  const chips: HeroHighlight[] = [];
  const d = q.data;
  if (d) {
    if (d.mine.overdue) chips.push({ label: pl(d.mine.overdue, "{n} overdue return", "{n} overdue returns"), href: "/my-assets", tone: "warn" });
    if (d.mine.unconfirmed) chips.push({ label: pl(d.mine.unconfirmed, "{n} receipt to confirm", "{n} receipts to confirm"), href: "/my-assets", tone: "warn" });
    if (d.custody?.overdueNow) chips.push({ label: pl(d.custody.overdueNow, "{n} overdue return across the company", "{n} overdue returns across the company"), href: "/assets/analytics", tone: "warn" });
    if (d.maintenance?.overdue) chips.push({ label: pl(d.maintenance.overdue, "{n} overdue work order", "{n} overdue work orders"), href: "/maintenance", tone: "warn" });
    if (d.stock?.low) chips.push({ label: pl(d.stock.low, "{n} stock item running low", "{n} stock items running low"), href: "/stock?low=1", tone: "warn" });
    if (d.renewals?.expired) chips.push({ label: pl(d.renewals.expired, "{n} document has expired", "{n} documents have expired"), href: "/assets/renewals?view=expired", tone: "warn" });
    if (d.renewals?.dueSoon) chips.push({ label: pl(d.renewals.dueSoon, "{n} document to renew soon", "{n} documents to renew soon"), href: "/assets/renewals", tone: "info" });
    if (!d.renewals && d.mine.renewalsDue) chips.push({ label: pl(d.mine.renewalsDue, "{n} document on your assets to renew", "{n} documents on your assets to renew"), href: "/my-assets", tone: "warn" });
    if (d.register?.warrantyWithin30) chips.push({ label: pl(d.register.warrantyWithin30, "{n} warranty ending within 30 days", "{n} warranties ending within 30 days"), href: "/assets", tone: "info" });
    if (d.custody?.requestsPending) chips.push({ label: pl(d.custody.requestsPending, "{n} request waiting", "{n} requests waiting"), href: "/asset-requests", tone: "info" });
    if (d.stocktake?.open) chips.push({ label: t("A stocktake is open"), href: "/assets/stocktakes", tone: "info" });
    if (!chips.length) chips.push({ label: t("All clear — nothing needs attention"), tone: "ok" });
  }
  return (
    <>
      <GreetingHero name={first} subtitle={t("Here's how your assets and the asset programme are doing today.")} highlights={chips} />
      <QueryBoundary q={q} rows={6}>{(d) => {
        const m = d.mine; const any = d.register || d.custody || d.stocktake || d.maintenance || d.finance;
        const seg = (d.register?.byStatus ?? []).map((s, i) => ({ label: t(STATUS[s.label] ?? s.label), value: s.value, color: PALETTE[i % PALETTE.length] }));
        return (
          <>
            <KpiRow>
              <Kpi label={t("Assets with you")} value={m.holding} hint={m.holding ? t("See My Assets") : undefined} href="/my-assets" />
              <Kpi label={t("Due back within 7 days")} value={m.dueSoon} tone={m.dueSoon > 0 ? "warn" : undefined} />
              <Kpi label={t("Overdue")} value={m.overdue} tone={m.overdue > 0 ? "bad" : "good"} />
              <Kpi label={t("Receipts to confirm")} value={m.unconfirmed} tone={m.unconfirmed > 0 ? "warn" : undefined} hint={m.unconfirmed ? t("Confirm now") : undefined} href="/my-assets" />
              {m.requestsPending > 0 && <Kpi label={t("My requests waiting")} value={m.requestsPending} />}
            </KpiRow>
            {!any && <EmptyState title={t("Nothing more to show")} description={t("Your role has no organisation-wide asset data. Your own assets are above.")} />}
            {d.register && (
              <Section title={t("Register")} href="/assets/analytics">
                <KpiRow>
                  <Kpi label={t("Active assets")} value={d.register.total} />
                  <Kpi label={t("In use")} value={`${d.register.utilizationPercent}%`} />
                  <Kpi label={t("Warranty ends within 30 days")} value={d.register.warrantyWithin30} tone={d.register.warrantyWithin30 > 0 ? "warn" : undefined} />
                </KpiRow>
                <ChartGrid>
                  <ChartCard title={t("By status")}>{seg.length ? <div className="donut-wrap"><DonutChart segments={seg} centerLabel={t("assets")} label={t("Assets by status")} /><DonutLegend segments={seg} /></div> : <p className="muted">{t("Nothing to show yet.")}</p>}</ChartCard>
                  <ChartCard title={t("By category")}><BarList label={t("Assets by category")} items={d.register.byCategory} /></ChartCard>
                </ChartGrid>
              </Section>
            )}
            {(d.custody || d.stocktake || d.maintenance || d.finance) && (
              <div className="dash-grid">
                {d.custody && (
                  <Section title={t("Custody")} href="/assets/analytics">
                    <KpiRow><Kpi label={t("Held right now")} value={d.custody.heldNow} /><Kpi label={t("Overdue returns")} value={d.custody.overdueNow} tone={d.custody.overdueNow > 0 ? "bad" : "good"} /></KpiRow>
                  </Section>
                )}
                {d.maintenance && (
                  <Section title={t("Maintenance")} href="/maintenance/analytics">
                    <KpiRow><Kpi label={t("Open work")} value={d.maintenance.open} /><Kpi label={t("Overdue")} value={d.maintenance.overdue} tone={d.maintenance.overdue > 0 ? "bad" : "good"} /></KpiRow>
                  </Section>
                )}
                {d.stocktake && (
                  <Section title={t("Stocktake")} href="/assets/analytics">
                    <KpiRow><Kpi label={t("Latest accuracy")} value={d.stocktake.latestAccuracy === null ? "—" : `${d.stocktake.latestAccuracy}%`} hint={d.stocktake.open ? t("{n} open now", { n: d.stocktake.open }) : undefined} /></KpiRow>
                  </Section>
                )}
                {d.finance && (
                  <Section title={t("Finance")} href="/finance/analytics">
                    <KpiRow>{d.finance.currencies.map((c) => <Kpi key={c.currency} label={t("Book value ({cur})", { cur: c.currency })} value={moneyShort(c.bookValue, c.currency)} hint={`${t("Cost")} ${moneyShort(c.cost, c.currency)}`} />)}{d.finance.noPolicy > 0 && <Kpi label={t("Without a policy")} value={d.finance.noPolicy} tone="warn" />}</KpiRow>
                  </Section>
                )}
              </div>
            )}
          </>
        );
      }}</QueryBoundary>
    </>
  );
}
