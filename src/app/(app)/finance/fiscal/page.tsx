"use client";

import { useListView, useClampPage } from "@/lib/list-view";
import { ListBar, ListPager, ServerPager } from "@/components/data/list-view";
import { useState } from "react";
import { Download } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Field, TextInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { Kpi, KpiRow, money } from "@/components/charts/analytics";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { FiscalReport, FiscalRow } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

const GROUP: Record<string, string> = { Group1: "Group 1", Group2: "Group 2", Group3: "Group 3", Group4: "Group 4", BuildingPermanent: "Permanent building", BuildingNonPermanent: "Non-permanent building" };

/** Tax (fiscal) depreciation for one year next to what was booked commercially. Calculated from the tax group's rules; indicative until a tax advisor confirms them. */
export default function FiscalPage() {
  const [year, setYear] = useState(String(new Date().getFullYear()));
  const y = Number(year); const valid = Number.isInteger(y) && y >= 2000 && y <= new Date().getFullYear() + 30;
  const q = useQuery(() => (valid ? get<FiscalReport>("/api/finance/fiscal", { year: y }) : Promise.resolve(null as FiscalReport | null)), [y, valid]);
  const rows = q.data?.rows ?? [];
  const view = useListView(rows, { text: (r) => `${r.tag} ${r.name}`, filters: { group: (r) => t(GROUP[r.group] ?? r.group) } });
  const cols: Column<FiscalRow>[] = [
    { key: "tag", header: t("Tag"), cell: (r) => <b>{r.tag}</b> }, { key: "name", header: t("Asset"), cell: (r) => r.name },
    { key: "g", header: t("Tax group"), className: "hide-md", cell: (r) => <>{t(GROUP[r.group] ?? r.group)}<small className="sub">{r.method === "DecliningBalance" ? t("Declining balance") : t("Straight line")}</small></> },
    { key: "f", header: t("Tax depreciation"), cell: (r) => money(r.fiscalForYear, r.currency) },
    { key: "c", header: t("Commercial"), className: "hide-sm", cell: (r) => money(r.commercialForYear, r.currency) },
    { key: "d", header: t("Difference"), cell: (r) => money(r.difference, r.currency) },
    { key: "b", header: t("Tax book value"), className: "hide-md", cell: (r) => money(r.fiscalBookValue, r.currency) },
  ];
  return (
    <Require perm="finance.read">
      <PageHeader title={t("Fiscal depreciation")} description={t("Tax depreciation by group, next to the commercial figures. Set each asset's tax group on its Finance tab.")}
        actions={valid ? <a className="btn" href={`/api/finance/fiscal/export?year=${y}`} download><Download size={16} /> {t("Export CSV")}</a> : undefined} />
      <p className="field-help">{t("Indicative: calculated from the group's rules (4, 8, 16 or 20 years; buildings 20 or 10 years; no residual value). Confirm with your tax advisor before filing.")}</p>
      <Panel>
        <div className="row" style={{ gap: 12, alignItems: "end", flexWrap: "wrap", marginBottom: 10 }}>
          <Field label={t("Year")} htmlFor="fy-year" error={valid ? undefined : t("Choose a year between 2000 and 30 years from now.")}><TextInput id="fy-year" type="number" value={year} invalid={!valid} onChange={(e) => setYear(e.target.value)} /></Field>
        </div>
        {q.data && q.data.totals.length > 0 && <KpiRow>{q.data.totals.map((c) => <Kpi key={c.currency} label={`${t("Tax depreciation")} (${c.currency})`} value={money(c.fiscalForYear, c.currency)} hint={`${t("Commercial")} ${money(c.commercialForYear, c.currency)} · ${t("Difference")} ${money(c.difference, c.currency)}`} />)}</KpiRow>}
        {q.data?.truncated && <div className="form-alert err" role="alert">{t("Only the first 2000 assets are shown. Export or narrow down the tax groups.")}</div>}
        {rows.length > 0 && <ListBar view={view} label={t("Search assets")} placeholder={t("Search by tag or name…")} filters={{ group: t("Tax groups") }} />}
        {!q.loading && !q.error && valid && rows.length === 0 ? <EmptyState title={t("Nothing for this year")} description={t("No asset has a tax group that is depreciating in this year.")} />
          : <DataTable label={t("Fiscal depreciation")} columns={cols} rows={view.pageRows} emptyMessage={t("Nothing matches your search.")} rowKey={(r) => r.assetId} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
        <ListPager view={view} noun={t("assets")} />
      </Panel>
    </Require>
  );
}
