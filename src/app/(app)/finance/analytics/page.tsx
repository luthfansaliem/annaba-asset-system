"use client";

import { PageHeader } from "@/components/page-header";
import { Require } from "@/components/page-guard";
import { FinanceAnalyticsPanel } from "@/components/analytics/views";
import { t } from "@/i18n";

export default function FinanceAnalyticsPage() {
  return (
    <Require perm="finance.read">
      <PageHeader title={t("Finance analytics")} description={t("Book value, depreciation and disposals, per currency. Figures are live.")} />
      <FinanceAnalyticsPanel />
    </Require>
  );
}
