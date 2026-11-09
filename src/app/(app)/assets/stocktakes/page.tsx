"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Plus } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Overlay } from "@/components/ui/overlay";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { Require } from "@/components/page-guard";
import { get, post } from "@/lib/api/client";
import type { AssetCategory, AssetLocation, StocktakeSummary } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

function StartDrawer({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: (id: string) => void }) {
  const run = useRun(); const [name, setName] = useState(""); const [loc, setLoc] = useState(""); const [cat, setCat] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const locs = useQuery(() => (open ? get<AssetLocation[]>("/api/locations") : Promise.resolve([] as AssetLocation[])), [open]);
  const cats = useQuery(() => (open ? get<AssetCategory[]>("/api/asset-categories") : Promise.resolve([] as AssetCategory[])), [open]);
  useEffect(() => { if (open) { setName(`${t("Count")} ${new Date().toLocaleDateString()}`); setLoc(""); setCat(""); setErr({}); setForm(""); } }, [open]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    if (name.trim().length < 3) { setErr({ name: t("Use at least 3 characters.") }); return; }
    setBusy(true);
    const r = await run(() => post<StocktakeSummary>("/api/stocktakes", { name: name.trim(), locationId: loc || null, categoryId: cat || null }), t("Count started."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(r.data.id); return; }
    setErr({ name: r.fields?.name ?? "", locationId: r.fields?.locationId ?? "", categoryId: r.fields?.categoryId ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Start a count")} description={t("The list of assets to find is frozen when you start, so later changes don't move the goalposts.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="stocktake-form" disabled={busy}>{busy ? t("Starting…") : t("Start count")}</Button></>}>
      <form id="stocktake-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Name")} htmlFor="sk-name" required error={err.name}><TextInput id="sk-name" data-autofocus value={name} invalid={!!err.name} onChange={(e) => setName(e.target.value)} /></Field>
        <Field label={t("Only this location (and what is inside it)")} htmlFor="sk-loc" error={err.locationId}><SelectInput id="sk-loc" value={loc} options={[{ value: "", label: t("— Everywhere —") }, ...(locs.data ?? []).filter((l) => !l.archived).map((l) => ({ value: l.id, label: l.name }))]} onChange={(e) => setLoc(e.target.value)} /></Field>
        <Field label={t("Only this category")} htmlFor="sk-cat" error={err.categoryId}><SelectInput id="sk-cat" value={cat} options={[{ value: "", label: t("— All categories —") }, ...(cats.data ?? []).filter((c) => !c.archived).map((c) => ({ value: c.id, label: c.name }))]} onChange={(e) => setCat(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

export default function StocktakesPage() {
  const { can } = useAuth(); const router = useRouter(); const [start, setStart] = useState(false);
  const q = useQuery(() => get<StocktakeSummary[]>("/api/stocktakes"), []);
  const rows = q.data ?? [];
  const cols: Column<StocktakeSummary>[] = [
    { key: "n", header: t("Count"), cell: (s) => <Link href={`/assets/stocktakes/${s.id}`}><b>{s.name}</b></Link> },
    { key: "s", header: t("Status"), cell: (s) => s.status === "Open" ? <Badge tone="orange">{t("Open")}</Badge> : <Badge tone="green">{t("Closed")}</Badge> },
    { key: "sc", header: t("Scope"), className: "hide-sm", cell: (s) => [s.scopeLocationName, s.scopeCategoryName].filter(Boolean).join(" · ") || t("Everything") },
    { key: "f", header: t("Found"), cell: (s) => `${s.found}/${s.expected} (${s.foundPercent}%)` },
    { key: "d", header: t("Differences"), className: "hide-sm", cell: (s) => s.missing + s.foundElsewhere + s.damaged + s.unexpected },
    { key: "u", header: t("To resolve"), className: "hide-md", cell: (s) => s.unresolved },
    { key: "t", header: t("Started"), className: "hide-md", cell: (s) => fmtDate(s.startedAt) },
  ];
  return (
    <Require perm="stocktake.read">
      <PageHeader title={t("Stocktakes")} description={t("Count what is really there and settle every difference with the register.")}
        actions={can("stocktake.manage") && <Button variant="primary" onClick={() => setStart(true)}><Plus size={16} /> {t("Start a count")}</Button>} />
      <Panel>
        {!q.loading && !q.error && rows.length === 0
          ? <EmptyState title={t("No counts yet")} description={t("Start a count to check the register against what is on the shelves.")} />
          : <DataTable label={t("Stocktakes")} columns={cols} rows={rows} rowKey={(s) => s.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
      </Panel>
      <StartDrawer open={start} onClose={() => setStart(false)} onDone={(id) => router.push(`/assets/stocktakes/${id}`)} />
    </Require>
  );
}
