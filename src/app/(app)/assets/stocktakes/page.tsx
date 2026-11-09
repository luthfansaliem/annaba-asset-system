"use client";

import { useListView, useClampPage } from "@/lib/list-view";
import { ListBar, ListPager, ServerPager } from "@/components/data/list-view";
import { useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { CalendarClock, Plus } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Overlay } from "@/components/ui/overlay";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { Require } from "@/components/page-guard";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { del, get, post, put } from "@/lib/api/client";
import type { AssetCategory, AssetLocation, StocktakeScheduleRow, StocktakeSummary } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

function StartDrawer({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: (id: string) => void }) {
  const run = useRun(); const [name, setName] = useState(""); const [loc, setLoc] = useState(""); const [cat, setCat] = useState(""); const [pct, setPct] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const locs = useQuery(() => (open ? get<AssetLocation[]>("/api/locations") : Promise.resolve([] as AssetLocation[])), [open]);
  const cats = useQuery(() => (open ? get<AssetCategory[]>("/api/asset-categories") : Promise.resolve([] as AssetCategory[])), [open]);
  useEffect(() => { if (open) { setName(`${t("Count")} ${new Date().toLocaleDateString()}`); setLoc(""); setCat(""); setPct(""); setErr({}); setForm(""); } }, [open]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    if (name.trim().length < 3) { setErr({ name: t("Use at least 3 characters.") }); return; }
    if (pct.trim() !== "" && !(Number.isInteger(Number(pct)) && Number(pct) >= 1 && Number(pct) <= 100)) { setErr({ samplePercent: t("Use 1–100 percent (leave empty to count everything).") }); return; }
    setBusy(true);
    const r = await run(() => post<StocktakeSummary>("/api/stocktakes", { name: name.trim(), locationId: loc || null, categoryId: cat || null, samplePercent: pct.trim() === "" ? null : Number(pct) }), t("Count started."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(r.data.id); return; }
    setErr({ name: r.fields?.name ?? "", locationId: r.fields?.locationId ?? "", categoryId: r.fields?.categoryId ?? "", samplePercent: r.fields?.samplePercent ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Start a count")} description={t("The list of assets to find is frozen when you start, so later changes don't move the goalposts.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="stocktake-form" disabled={busy}>{busy ? t("Starting…") : t("Start count")}</Button></>}>
      <form id="stocktake-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Name")} htmlFor="sk-name" required error={err.name}><TextInput id="sk-name" data-autofocus value={name} invalid={!!err.name} onChange={(e) => setName(e.target.value)} /></Field>
        <Field label={t("Only this location (and what is inside it)")} htmlFor="sk-loc" error={err.locationId}><SelectInput id="sk-loc" value={loc} options={[{ value: "", label: t("— Everywhere —") }, ...(locs.data ?? []).filter((l) => !l.archived).map((l) => ({ value: l.id, label: l.name }))]} onChange={(e) => setLoc(e.target.value)} /></Field>
        <Field label={t("Only this category")} htmlFor="sk-cat" error={err.categoryId}><SelectInput id="sk-cat" value={cat} options={[{ value: "", label: t("— All categories —") }, ...(cats.data ?? []).filter((c) => !c.archived).map((c) => ({ value: c.id, label: c.name }))]} onChange={(e) => setCat(e.target.value)} /></Field>
        <Field label={t("Spot check: share of assets to count (%)")} htmlFor="sk-pct" error={err.samplePercent}><TextInput id="sk-pct" inputMode="numeric" value={pct} placeholder={t("Empty = count everything")} invalid={!!err.samplePercent} onChange={(e) => setPct(e.target.value)} /></Field>
        {pct.trim() !== "" && <p className="field-help">{t("A random share of the assets is picked when you start. Only those are counted.")}</p>}
      </form>
    </Overlay>
  );
}

/** STK-006 — a count that starts by itself every so many months, as a full count or a random spot check. */
function ScheduleDrawer({ open, item, onClose, onDone }: { open: boolean; item: StocktakeScheduleRow | null; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [name, setName] = useState(""); const [loc, setLoc] = useState(""); const [cat, setCat] = useState(""); const [pct, setPct] = useState(""); const [every, setEvery] = useState("3"); const [first, setFirst] = useState(""); const [active, setActive] = useState(true);
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const locs = useQuery(() => (open ? get<AssetLocation[]>("/api/locations") : Promise.resolve([] as AssetLocation[])), [open]);
  const cats = useQuery(() => (open ? get<AssetCategory[]>("/api/asset-categories") : Promise.resolve([] as AssetCategory[])), [open]);
  useEffect(() => {
    if (!open) return;
    setName(item?.name ?? ""); setLoc(item?.locationId ?? ""); setCat(item?.categoryId ?? ""); setPct(item?.samplePercent ? String(item.samplePercent) : ""); setEvery(String(item?.everyMonths ?? 3));
    setFirst(item?.nextDueDate ?? new Date().toISOString().slice(0, 10)); setActive(item?.active ?? true); setErr({}); setForm("");
  }, [open, item]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (name.trim().length < 3) n.name = t("Use at least 3 characters.");
    if (!(Number.isInteger(Number(every)) && Number(every) >= 1 && Number(every) <= 24)) n.everyMonths = t("Use 1–24 months.");
    if (pct.trim() !== "" && !(Number.isInteger(Number(pct)) && Number(pct) >= 1 && Number(pct) <= 100)) n.samplePercent = t("Use 1–100 percent (leave empty to count everything).");
    setErr(n); if (Object.keys(n).length) return;
    const body = { name: name.trim(), locationId: loc || null, categoryId: cat || null, samplePercent: pct.trim() === "" ? null : Number(pct), everyMonths: Number(every), firstDueDate: first || null, active, version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/stocktake-schedules/${item.id}`, body) : post("/api/stocktake-schedules", body)), t("Schedule saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ name: fe.name ?? "", everyMonths: fe.everyMonths ?? "", samplePercent: fe.samplePercent ?? "", firstDueDate: fe.firstDueDate ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={item ? t("Edit schedule") : t("Schedule a count")} description={t("A count starts by itself on the due date. If another count is still open, it waits.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="schedule-form" disabled={busy}>{busy ? t("Saving…") : t("Save schedule")}</Button></>}>
      <form id="schedule-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Name")} htmlFor="ss-name" required error={err.name}><TextInput id="ss-name" data-autofocus value={name} invalid={!!err.name} onChange={(e) => setName(e.target.value)} /></Field>
        <div className="fgrid">
          <Field label={t("Repeat every (months)")} htmlFor="ss-every" required error={err.everyMonths}><TextInput id="ss-every" inputMode="numeric" value={every} invalid={!!err.everyMonths} onChange={(e) => setEvery(e.target.value)} /></Field>
          <Field label={t("Next count on")} htmlFor="ss-first" error={err.firstDueDate}><TextInput id="ss-first" type="date" value={first} onChange={(e) => setFirst(e.target.value)} /></Field>
        </div>
        <Field label={t("Only this location (and what is inside it)")} htmlFor="ss-loc"><SelectInput id="ss-loc" value={loc} options={[{ value: "", label: t("— Everywhere —") }, ...(locs.data ?? []).filter((l) => !l.archived).map((l) => ({ value: l.id, label: l.name }))]} onChange={(e) => setLoc(e.target.value)} /></Field>
        <Field label={t("Only this category")} htmlFor="ss-cat"><SelectInput id="ss-cat" value={cat} options={[{ value: "", label: t("— All categories —") }, ...(cats.data ?? []).filter((c) => !c.archived).map((c) => ({ value: c.id, label: c.name }))]} onChange={(e) => setCat(e.target.value)} /></Field>
        <Field label={t("Spot check: share of assets to count (%)")} htmlFor="ss-pct" error={err.samplePercent}><TextInput id="ss-pct" inputMode="numeric" value={pct} placeholder={t("Empty = count everything")} invalid={!!err.samplePercent} onChange={(e) => setPct(e.target.value)} /></Field>
        {item && <label className="row" style={{ gap: 8 }}><input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} /> {t("Active")}</label>}
      </form>
    </Overlay>
  );
}

function SchedulesPanel({ manage }: { manage: boolean }) {
  const run = useRun(); const q = useQuery(() => get<StocktakeScheduleRow[]>("/api/stocktake-schedules"), []);
  const [edit, setEdit] = useState<StocktakeScheduleRow | null>(null); const [open, setOpen] = useState(false); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const rows = q.data ?? [];
  const remove = (s: StocktakeScheduleRow) => setConfirm({
    title: t("Remove {name}?", { name: s.name }), danger: true, confirmLabel: t("Remove"), body: <>{t("Counts it already started stay. It just stops repeating.")}</>,
    onConfirm: async () => { if ((await run(() => del(`/api/stocktake-schedules/${s.id}`), t("Schedule removed."))).ok) q.reload(); },
  });
  return (
    <Panel title={t("Scheduled counts")} description={t("Counts that start by themselves, for example a spot check every quarter.")}
      actions={manage ? <Button size="sm" onClick={() => { setEdit(null); setOpen(true); }}><CalendarClock size={14} /> {t("Schedule a count")}</Button> : undefined}>
      {rows.length === 0 ? <p className="muted">{t("Nothing scheduled.")}</p> : (
        <table className="tbl" aria-label={t("Scheduled counts")}>
          <thead><tr><th>{t("Name")}</th><th className="hide-sm">{t("Scope")}</th><th>{t("Every")}</th><th>{t("Next count")}</th><th className="hide-sm">{t("Status")}</th>{manage && <th />}</tr></thead>
          <tbody>{rows.map((s) => (
            <tr key={s.id}>
              <td><b>{s.name}</b>{s.samplePercent ? <small className="sub">{t("Spot check: {n}%", { n: s.samplePercent })}</small> : null}</td>
              <td className="hide-sm">{[s.locationName, s.categoryName].filter(Boolean).join(" · ") || t("Everything")}</td>
              <td>{t("{n} months", { n: s.everyMonths })}</td><td>{fmtDate(s.nextDueDate)}</td>
              <td className="hide-sm">{s.active ? <Badge tone="green">{t("Active")}</Badge> : <Badge tone="gray">{t("Paused")}</Badge>}</td>
              {manage && <td><span className="row" style={{ gap: 6 }}><Button size="sm" onClick={() => { setEdit(s); setOpen(true); }}>{t("Edit")}</Button><Button size="sm" variant="danger-outline" aria-label={t("Remove {name}", { name: s.name })} onClick={() => remove(s)}>{t("Remove")}</Button></span></td>}
            </tr>))}</tbody>
        </table>)}
      <ScheduleDrawer open={open} item={edit} onClose={() => setOpen(false)} onDone={q.reload} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Panel>
  );
}

export default function StocktakesPage() {
  const { can } = useAuth(); const router = useRouter(); const [start, setStart] = useState(false);
  const q = useQuery(() => get<StocktakeSummary[]>("/api/stocktakes"), []);
  const rows = q.data ?? [];
  const view = useListView(rows, { text: (s) => `${s.name} ${s.scopeLocationName ?? ""} ${s.scopeCategoryName ?? ""}`, filters: { status: (s) => s.status } });
  const cols: Column<StocktakeSummary>[] = [
    { key: "n", header: t("Count"), cell: (s) => <Link href={`/assets/stocktakes/${s.id}`}><b>{s.name}</b></Link> },
    { key: "s", header: t("Status"), cell: (s) => s.status === "Open" ? <Badge tone="orange">{t("Open")}</Badge> : <Badge tone="green">{t("Closed")}</Badge> },
    { key: "sc", header: t("Scope"), className: "hide-sm", cell: (s) => <>{[s.scopeLocationName, s.scopeCategoryName].filter(Boolean).join(" · ") || t("Everything")}{s.samplePercent ? <small className="sub">{t("Spot check: {n}% of {total}", { n: s.samplePercent, total: s.scopeTotal ?? "?" })}</small> : null}</> },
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
        {rows.length > 0 && <ListBar view={view} label={t("Search counts")} placeholder={t("Search by name or scope…")} filters={{ status: t("Statuses") }} />}
        {!q.loading && !q.error && rows.length === 0
          ? <EmptyState title={t("No counts yet")} description={t("Start a count to check the register against what is on the shelves.")} />
          : <DataTable label={t("Stocktakes")} columns={cols} rows={view.pageRows} emptyMessage={t("Nothing matches your search.")} rowKey={(s) => s.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
        <ListPager view={view} noun={t("counts")} />
      </Panel>
      <SchedulesPanel manage={can("stocktake.manage")} />
      <StartDrawer open={start} onClose={() => setStart(false)} onDone={(id) => router.push(`/assets/stocktakes/${id}`)} />
    </Require>
  );
}
