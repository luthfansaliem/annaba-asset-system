"use client";

import { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { KpiRow } from "@/components/charts/analytics";
import { PageHeader } from "@/components/page-header";
import { Card, Panel } from "@/components/ui/card";
import { Tabs } from "@/components/ui/tabs";
import { SelectInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { ServerPager } from "@/components/data/list-view";
import { EmptyState } from "@/components/data/empty-state";
import { RENEWAL_KINDS, RenewalStateBadge, renewalLabel } from "@/components/assets/vehicle";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { Paged, RenewalItem, RenewalSummary } from "@/lib/api/types";
import { useDebounced, useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { t } from "@/i18n";

type View = "due" | "expired" | "all";
const SIZE = 50;

function Tile({ label, value, tone }: { label: string; value: number; tone?: string }) {
  return <Card className="stat"><div><small>{label}</small><div className="v" style={tone && value > 0 ? { color: tone } : undefined}>{value}</div></div></Card>;
}

/** Every document with an end date across the register (STNK, vehicle tax, KIR, insurance, permits), soonest first. Renewing happens on the asset's page. */
function Renewals() {
  const params = useSearchParams();
  const [view, setView] = useState<View>(params.get("view") === "expired" ? "expired" : params.get("view") === "all" ? "all" : "due");
  const [kind, setKind] = useState(""); const [q, setQ] = useState(""); const dq = useDebounced(q, 250); const [page, setPage] = useState(1);
  const sum = useQuery(() => get<RenewalSummary>("/api/renewals/summary"), []);
  const list = useQuery(() => get<Paged<RenewalItem>>("/api/renewals", { view, kind: kind || undefined, q: dq.trim() || undefined, page, pageSize: SIZE }), [view, kind, dq, page]);
  useEffect(() => setPage(1), [view, kind, dq]);
  const rows = list.data?.data ?? []; const total = list.data?.total ?? 0;
  const cols: Column<RenewalItem>[] = [
    { key: "a", header: t("Asset"), cell: (r) => <><Link href={`/assets/${r.assetId}`}><b>{r.assetTag}</b></Link><small className="sub">{r.assetName}</small></> },
    { key: "d", header: t("Document"), cell: (r) => <>{renewalLabel(r.kind, r.title)}{r.number && <small className="sub">{r.number}</small>}</> },
    { key: "e", header: t("Valid until"), cell: (r) => fmtDate(r.expiresOn) },
    { key: "s", header: t("Status"), cell: (r) => <RenewalStateBadge item={r} /> },
    { key: "h", header: t("Held by"), className: "hide-sm", cell: (r) => r.holderName ?? "—" },
    { key: "l", header: t("Location"), className: "hide-md", cell: (r) => r.locationName ?? "—" },
  ];
  const s = sum.data;
  return (
    <Require perm="assets.read">
      <PageHeader title={t("Documents to renew")} description={t("STNK, vehicle tax, KIR, insurance and permits across all assets, soonest first. Open an asset to renew its document.")}
        actions={<Link className="btn" href="/reports?key=renewals">{t("Report and CSV")}</Link>} />
      {s && <KpiRow><Tile label={t("Expired")} value={s.expired} tone="#ef4444" /><Tile label={t("Renew soon")} value={s.dueSoon} tone="#f59e0b" /><Tile label={t("All documents")} value={s.total} /></KpiRow>}
      <Panel>
        <Tabs variant="segmented" label={t("Show")} value={view} onChange={setView} items={[{ key: "due", label: t("Needs attention") }, { key: "expired", label: t("Expired") }, { key: "all", label: t("All") }]} />
        <div className="row" style={{ gap: 12, margin: "10px 0", flexWrap: "wrap" }}>
          <div className="fld search-f"><input aria-label={t("Search documents")} placeholder={t("Search by asset, plate or policy number…")} value={q} onChange={(e) => setQ(e.target.value)} /></div>
          <div style={{ minWidth: 220 }}><SelectInput aria-label={t("Document")} value={kind} options={[{ value: "", label: t("All documents") }, ...RENEWAL_KINDS.map((k) => ({ value: k, label: renewalLabel(k) }))]} onChange={(e) => setKind(e.target.value)} /></div>
        </div>
        {!list.loading && !list.error && rows.length === 0
          ? <EmptyState title={view === "all" ? t("No documents yet") : t("Nothing to renew")} description={view === "all" ? t("Add STNK, tax, KIR or insurance dates on an asset's Meter & documents tab.") : t("No document has expired or is inside its reminder window.")} />
          : <DataTable label={t("Documents to renew")} columns={cols} rows={rows} rowKey={(r) => r.id} loading={list.data === undefined && list.loading} error={list.error?.message ?? null} onRetry={list.reload} />}
        <ServerPager page={page} size={SIZE} total={total} onPage={setPage} noun={t("documents")} />
      </Panel>
    </Require>
  );
}

export default function RenewalsPage() { return <Suspense><Renewals /></Suspense>; }
