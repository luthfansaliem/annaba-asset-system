"use client";

import { useState } from "react";
import { PageHeader } from "@/components/page-header";
import { Tabs } from "@/components/ui/tabs";
import { Require } from "@/components/page-guard";
import { CustodyAnalyticsPanel, RegisterAnalyticsPanel, StocktakeAnalyticsPanel } from "@/components/analytics/views";
import { useAuth } from "@/lib/auth";
import { t } from "@/i18n";

type Tab = "register" | "custody" | "stocktake";

/** Analytics for the register, custody and stocktake modules. A tab only appears for people who may read that module. */
export default function AssetAnalyticsPage() {
  const { can } = useAuth(); const [tab, setTab] = useState<Tab>("register");
  const tabs = [{ key: "register" as Tab, label: t("Register") }, { key: "custody" as Tab, label: t("Custody") }, ...(can("stocktake.read") ? [{ key: "stocktake" as Tab, label: t("Stocktake") }] : [])];
  return (
    <Require perm="assets.read">
      <PageHeader title={t("Asset analytics")} description={t("How the register, custody and counts are doing. Figures are live.")} />
      <Tabs variant="segmented" label={t("Analytics sections")} value={tab} onChange={setTab} items={tabs} />
      <div style={{ marginTop: 14 }}>
        {tab === "register" && <RegisterAnalyticsPanel />}
        {tab === "custody" && <CustodyAnalyticsPanel />}
        {tab === "stocktake" && can("stocktake.read") && <StocktakeAnalyticsPanel />}
      </div>
    </Require>
  );
}
