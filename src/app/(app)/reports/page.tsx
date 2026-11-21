"use client";

import { useListView } from "@/lib/list-view";
import { ListBar, ListPager } from "@/components/data/list-view";
import { useEffect, useState } from "react";
import { Download } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { EmptyState } from "@/components/data/empty-state";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { ReportInfo, ReportResult } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { reportCell } from "@/lib/format";
import { t } from "@/i18n";

const iso = (d: Date) => d.toISOString().slice(0, 10);
const COLUMN: Record<string, string> = {
  holder: "Holder", email: "Email", tag: "Tag", asset: "Asset", since: "Since", return_by: "Return by", condition: "Condition", location: "Location", code: "Code", assets: "Assets", in_use: "In use", in_stock: "In stock",
  category: "Category", warranty_until: "Warranty until", days_left: "Days left", when: "When", event: "Event", from: "From", to: "To", by: "By", reason: "Reason", status: "Status", last_location: "Last location",
  work_orders: "Work orders", hours: "Hours", currency: "Currency", cost: "Cost", document: "Document", number: "Document number", expires_on: "Valid until", item: "Item", group: "Group", unit: "Unit", qty: "Quantity", total_qty: "Total", min_qty: "Reorder level", low: "Below reorder level", avg_cost: "Average cost", value: "Value", cost_center: "Cost center", note: "Note",
  fills: "Fills", litres: "Litres", km_driven: "Km driven", km_per_litre: "Km per litre", amount: "Amount", cost_per_km: "Cost per km",
};

export default function ReportsPage() {
  const { can } = useAuth();
  const list = useQuery(() => get<ReportInfo[]>("/api/reports"), []);
  const [key, setKey] = useState(""); const [days, setDays] = useState("30"); const [from, setFrom] = useState(iso(new Date(Date.now() - 30 * 864e5))); const [to, setTo] = useState(iso(new Date()));
  useEffect(() => { const wanted = new URLSearchParams(window.location.search).get("key"); if (wanted) setKey(wanted); }, []); // e.g. /reports?key=renewals from "Documents to renew"
  const current = list.data?.find((r) => r.key === key) ?? list.data?.[0];
  const k = current?.key;
  const query = { days: current?.filters.includes("days") ? days : undefined, from: current?.filters.includes("from") ? from : undefined, to: current?.filters.includes("to") ? to : undefined };
  const res = useQuery(() => (k ? get<ReportResult>(`/api/reports/${k}`, query) : Promise.resolve(undefined)), [k, query.days, query.from, query.to]);
  const view = useListView(res.data?.rows, { text: (r) => r.map((c) => String(c ?? "")).join(" ") });
  const csvQuery = new URLSearchParams(Object.entries(query).filter(([, v]) => v) as [string, string][]).toString();

  return (
    <Require perm="asset_reports.read">
      <PageHeader title={t("Reports")} description={t("Ready-made views of the register. Every report can be downloaded.")}
        actions={k && can("asset_reports.export") && <a className="btn" href={`/api/reports/${k}/csv${csvQuery ? `?${csvQuery}` : ""}`} download><Download size={16} /> {t("Export CSV")}</a>} />
      {list.error ? <ErrorState message={list.error.message} onRetry={list.reload} /> : !list.data ? <SkeletonRows rows={3} /> : (
        <Panel>
          <div className="fgrid" style={{ marginBottom: 12 }}>
            <Field label={t("Report")} htmlFor="rp-key"><SelectInput id="rp-key" value={k ?? ""} options={list.data.map((r) => ({ value: r.key, label: t(r.title) }))} onChange={(e) => setKey(e.target.value)} /></Field>
            {current?.filters.includes("days") && <Field label={t("Ending within (days)")} htmlFor="rp-days"><TextInput id="rp-days" type="number" min={1} max={3650} value={days} onChange={(e) => setDays(e.target.value)} /></Field>}
            {current?.filters.includes("from") && <Field label={t("From")} htmlFor="rp-from"><TextInput id="rp-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>}
            {current?.filters.includes("to") && <Field label={t("To")} htmlFor="rp-to"><TextInput id="rp-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>}
          </div>
          {current && <p className="field-help">{t(current.description)}</p>}
          {res.error ? <ErrorState message={res.error.message} onRetry={res.reload} /> : res.loading && !res.data ? <SkeletonRows rows={5} />
            : !res.data || res.data.rows.length === 0 ? <EmptyState title={t("Nothing to show")} description={t("No rows match these filters.")} />
            : (
              <>
              <ListBar view={view} label={t("Search rows")} placeholder={t("Search rows…")} />
              <div className="tbl-wrap">
                <table className="tbl" aria-label={t(res.data.title)}>
                  <thead><tr>{res.data.columns.map((c) => <th key={c}>{t(COLUMN[c] ?? c)}</th>)}</tr></thead>
                  <tbody>{view.pageRows.length === 0 ? <tr><td colSpan={res.data.columns.length} className="tbl-empty">{t("Nothing matches your search.")}</td></tr> : view.pageRows.map((r, i) => <tr key={i}>{r.map((c, j) => <td key={j}>{reportCell(res.data!.columns[j], c)}</td>)}</tr>)}</tbody>
                </table>
                {res.data.truncated && <p className="field-help">{t("Only the first rows are shown. Download the CSV for the rest.")}</p>}
              </div>
              <ListPager view={view} noun={t("rows")} />
              </>
            )}
        </Panel>
      )}
    </Require>
  );
}
