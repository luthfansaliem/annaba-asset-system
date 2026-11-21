"use client";

import { useListView, useClampPage } from "@/lib/list-view";
import { ListBar, ListPager, ServerPager } from "@/components/data/list-view";
import { useState } from "react";
import Link from "next/link";
import { ArrowLeft, Plus } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { RowMenu } from "@/components/ui/menu";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { PriorityBadge, ScheduleDrawer } from "@/components/assets/maintenance-ui";
import { meterText } from "@/components/assets/vehicle";
import { Require } from "@/components/page-guard";
import { get, post } from "@/lib/api/client";
import type { MaintenanceSchedule } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

export default function SchedulesPage() {
  const { can } = useAuth(); const run = useRun(); const manage = can("maintenance.manage");
  const q = useQuery(() => get<MaintenanceSchedule[]>("/api/maintenance-schedules"), []);
  const [edit, setEdit] = useState<{ item: MaintenanceSchedule | null } | null>(null);
  const rows = q.data ?? [];
  const view = useListView(rows, { text: (s) => `${s.title} ${s.assetTag} ${s.assetName} ${s.assignedToName ?? ""}`, filters: { status: (s) => (s.active ? "Active" : "Paused") } });
  const cols: Column<MaintenanceSchedule>[] = [
    { key: "j", header: t("Job"), cell: (s) => <><b>{s.title}</b><small className="sub">{s.assetTag} · {s.assetName}</small></> },
    { key: "e", header: t("Every"), cell: (s) => <>{t("{n} days", { n: s.everyDays })}{s.everyMeter ? <small className="sub">{t("or {v}", { v: meterText(s.everyMeter, s.meterUnit) })}</small> : null}</> },
    { key: "n", header: t("Next due"), cell: (s) => <>{fmtDate(s.nextDueDate)}{s.nextDueMeter !== null ? <small className="sub">{t("or at {v} (now {now})", { v: meterText(s.nextDueMeter, s.meterUnit), now: meterText(s.meterValue, s.meterUnit) })}</small> : null}</> },
    { key: "p", header: t("Priority"), className: "hide-sm", cell: (s) => <PriorityBadge p={s.priority} /> },
    { key: "a", header: t("Assigned to"), className: "hide-md", cell: (s) => s.assignedToName ?? "—" },
    { key: "s", header: t("Status"), cell: (s) => (s.active ? <Badge tone="green">{t("Active")}</Badge> : <Badge tone="gray">{t("Paused")}</Badge>) },
    { key: "x", header: "", width: 44, cell: (s) => manage ? <RowMenu label={t("Actions for {name}", { name: s.title })} items={[{ label: t("Edit"), onSelect: () => setEdit({ item: s }) }]} /> : null },
  ];
  async function generate() { const r = await run(() => post<{ created: number }>("/api/maintenance-schedules/generate"), undefined, { silent: false }); if (r.ok) { q.reload(); } }
  return (
    <Require perm="maintenance.read">
      <p><Link href="/maintenance" className="link-btn"><ArrowLeft size={14} /> {t("Back to work orders")}</Link></p>
      <PageHeader title={t("Maintenance Schedules")} description={t("Routine jobs that raise a work order before each due date.")}
        actions={manage && <div className="row" style={{ gap: 8 }}><Button onClick={generate}>{t("Raise due work now")}</Button><Button variant="primary" onClick={() => setEdit({ item: null })}><Plus size={16} /> {t("New schedule")}</Button></div>} />
      <Panel>
        {rows.length > 0 && <ListBar view={view} label={t("Search schedules")} placeholder={t("Search by job or asset…")} filters={{ status: t("Statuses") }} />}
        {!q.loading && !q.error && rows.length === 0 ? <EmptyState title={t("No schedules yet")} description={t("Add one so routine upkeep is never forgotten.")} />
          : <DataTable label={t("Maintenance schedules")} columns={cols} rows={view.pageRows} emptyMessage={t("Nothing matches your search.")} rowKey={(s) => s.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
        <ListPager view={view} noun={t("schedules")} />
      </Panel>
      <ScheduleDrawer open={!!edit} item={edit?.item ?? null} onClose={() => setEdit(null)} onDone={q.reload} />
    </Require>
  );
}
