"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Field, TextInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { ServerPager } from "@/components/data/list-view";
import { EmptyState } from "@/components/data/empty-state";
import { fuelMoney, kmPerLitreText, litresText } from "@/components/assets/fuel";
import { meterText } from "@/components/assets/vehicle";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { FuelItem, Paged } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { t } from "@/i18n";

const SIZE = 50;

/** Every fuel fill across the vehicles, newest first. Logging and voiding happen on each vehicle's page. */
export default function FuelLogPage() {
  const { can } = useAuth();
  const [from, setFrom] = useState(""); const [to, setTo] = useState(""); const [page, setPage] = useState(1);
  const q = useQuery(() => get<Paged<FuelItem>>("/api/fuel", { from: from || undefined, to: to || undefined, page, pageSize: SIZE }), [from, to, page]);
  useEffect(() => setPage(1), [from, to]);
  const rows = q.data?.data ?? [];
  const cost = can("assets.view_cost");
  const cols: Column<FuelItem>[] = [
    { key: "d", header: t("Date"), cell: (f) => fmtDate(f.filledOn) },
    { key: "v", header: t("Vehicle"), cell: (f) => <><Link href={`/assets/${f.assetId}`}><b>{f.assetTag}</b></Link><small className="sub">{f.assetName}</small></> },
    { key: "l", header: t("Litres"), cell: (f) => litresText(f.litres) },
    ...(cost ? [{ key: "m", header: t("Amount"), cell: (f: FuelItem) => (f.amount !== undefined ? fuelMoney(f.amount, f.currency) : "—") }] : []),
    { key: "o", header: t("Odometer"), className: "hide-sm", cell: (f) => meterText(f.odometerKm, "Km") },
    { key: "k", header: t("Km/L"), cell: (f) => kmPerLitreText(f.kmPerLitre) },
    { key: "s", header: t("Station"), className: "hide-md", cell: (f) => f.station ?? "—" },
    { key: "b", header: t("By"), className: "hide-md", cell: (f) => <>{f.byName ?? "—"}{f.hasReceipt && <small className="sub"><a href={`/api/fuel/${f.id}/receipt`} target="_blank" rel="noreferrer">{t("Fuel receipt")}</a></small>}</> },
  ];
  return (
    <Require perm="assets.read">
      <PageHeader title={t("Fuel log")} description={t("Every fuel fill across the vehicles. Open a vehicle (Meter & documents tab) to log a fill or void a wrong one.")}
        actions={can("asset_reports.read") ? <Link className="btn" href="/reports?key=fuel">{t("Report and CSV")}</Link> : undefined} />
      <Panel>
        <div className="fgrid" style={{ maxWidth: 420, marginBottom: 10 }}>
          <Field label={t("From")} htmlFor="fl-from"><TextInput id="fl-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
          <Field label={t("To")} htmlFor="fl-to"><TextInput id="fl-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        </div>
        {!q.loading && !q.error && rows.length === 0
          ? <EmptyState title={t("No fills yet")} description={t("Drivers log fills from My Assets; vehicle managers on the vehicle's page.")} />
          : <DataTable label={t("Fuel log")} columns={cols} rows={rows} rowKey={(f) => f.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
        <ServerPager page={page} size={SIZE} total={q.data?.total ?? 0} onPage={setPage} noun={t("fills")} />
      </Panel>
    </Require>
  );
}
