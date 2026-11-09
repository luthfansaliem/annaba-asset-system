"use client";

import Link from "next/link";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { get } from "@/lib/api/client";
import type { MyAssetItem } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { t } from "@/i18n";

/** CUS-008 — what the signed-in person holds right now. Everyone can open this page; it only ever shows their own assets and never costs. */
export default function MyAssetsPage() {
  const q = useQuery(() => get<MyAssetItem[]>("/api/me/assets"), []);
  const rows = q.data ?? [];
  const cols: Column<MyAssetItem>[] = [
    { key: "tag", header: t("Tag"), cell: (a) => <b>{a.tag}</b> },
    { key: "name", header: t("Asset"), cell: (a) => <>{a.name}<small className="sub">{a.categoryName}</small></> },
    { key: "loc", header: t("Location"), className: "hide-sm", cell: (a) => a.locationName ?? "—" },
    { key: "since", header: t("With you since"), cell: (a) => fmtDate(a.assignedAt) },
    { key: "due", header: t("Return by"), className: "hide-sm", cell: (a) => (a.dueDate ? fmtDate(a.dueDate) : "—") },
    { key: "cond", header: t("Condition"), className: "hide-md", cell: (a) => t(a.conditionOut) },
  ];
  return (
    <>
      <PageHeader title={t("My Assets")} description={t("Equipment that is with you right now.")} />
      <Panel>
        {!q.loading && !q.error && rows.length === 0
          ? <EmptyState title={t("Nothing with you")} description={t("Assets handed to you appear here.")} />
          : <DataTable label={t("My assets")} columns={cols} rows={rows} rowKey={(a) => a.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
      </Panel>
    </>
  );
}
