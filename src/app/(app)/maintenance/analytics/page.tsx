"use client";

import { PageHeader } from "@/components/page-header";
import { Require } from "@/components/page-guard";
import { MaintenanceAnalyticsPanel } from "@/components/analytics/views";
import { t } from "@/i18n";

export default function MaintenanceAnalyticsPage() {
  return (
    <Require perm="maintenance.read">
      <PageHeader title={t("Maintenance analytics")} description={t("Workload, speed and what keeps breaking. Figures are live.")} />
      <MaintenanceAnalyticsPanel />
    </Require>
  );
}
