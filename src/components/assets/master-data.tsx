"use client";

import { useListView, useClampPage } from "@/lib/list-view";
import { ListBar, ListPager, ServerPager } from "@/components/data/list-view";
import { useState } from "react";
import Link from "next/link";
import { Plus, Trash2 } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Overlay } from "@/components/ui/overlay";
import { RowMenu } from "@/components/ui/menu";
import { Checkbox, Field, SelectInput, TextInput } from "@/components/ui/field";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { DataTable, type Column } from "@/components/data/data-table";
import { EmptyState } from "@/components/data/empty-state";
import { Require } from "@/components/page-guard";
import { get, post, put } from "@/lib/api/client";
import type { AssetCategory, AssetCostCenter, AssetLocation, CustomFieldDef } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

type Master = { id: string; archived: boolean; version: number; assetCount: number };
export type Errors = Record<string, string>;

/** Shared shell: header, "show archived", table, archive/restore with a confirmation, and the drawer the page supplies for add/edit. */
export function MasterShell<T extends Master>({ perm, title, description, addLabel, endpoint, noun, columns, form, emptyText, notice }: {
  perm: string; title: string; description: string; addLabel: string; endpoint: string; noun: string; notice?: React.ReactNode;
  columns: (h: { edit: (r: T) => void; toggle: (r: T) => void; canManage: boolean }) => Column<T>[];
  form: (s: { open: boolean; item: T | null; items: T[]; onClose: () => void; onDone: () => void }) => React.ReactNode;
  emptyText: string;
}) {
  const { can } = useAuth(); const run = useRun(); const canManage = can("asset_master.manage");
  const [archived, setArchived] = useState(false); const [drawer, setDrawer] = useState<{ item: T | null } | null>(null); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const q = useQuery(() => get<T[]>(endpoint, { includeArchived: archived || undefined }), [archived]);
  const rows = q.data ?? [];
  const view = useListView(rows, { text: (r) => Object.values(r as Record<string, unknown>).filter((v) => typeof v === "string" || typeof v === "number").join(" ") });
  const toggle = (r: T) => {
    const go = async () => { if ((await run(() => post(`${endpoint}/${r.id}/${r.archived ? "restore" : "archive"}`), r.archived ? t("{noun} restored.", { noun }) : t("{noun} archived.", { noun }))).ok) q.reload(); };
    if (r.archived) void go();
    else setConfirm({ title: t("Archive this {noun}?", { noun: noun.toLowerCase() }), danger: true, confirmLabel: t("Archive"), body: <>{t("It can't be chosen for new assets. Existing assets keep their link. You can restore it later.")}</>, onConfirm: () => void go() });
  };
  return (
    <Require perm={perm}>
      <PageHeader title={title} description={description} actions={canManage && <Button variant="primary" onClick={() => setDrawer({ item: null })}><Plus size={16} /> {addLabel}</Button>} />
      {notice}
      <Panel>
        {rows.length > 0 && <ListBar view={view} label={t("Search {noun}", { noun: noun.toLowerCase() })} placeholder={t("Search {noun}…", { noun: noun.toLowerCase() })} />}
        <label className="row" style={{ gap: 8, marginBottom: 10 }}><Checkbox checked={archived} onChange={(e) => setArchived(e.target.checked)} /> {t("Show archived")}</label>
        {!q.loading && !q.error && rows.length === 0
          ? <EmptyState title={emptyText} description="" action={canManage ? <Button variant="primary" onClick={() => setDrawer({ item: null })}><Plus size={15} /> {addLabel}</Button> : undefined} />
          : <DataTable label={title} columns={columns({ edit: (r) => setDrawer({ item: r }), toggle, canManage })} rows={view.pageRows} emptyMessage={t("Nothing matches your search.")} rowKey={(r) => r.id} loading={q.data === undefined && q.loading} error={q.error?.message ?? null} onRetry={q.reload} />}
        <ListPager view={view} noun={t("items")} />
      </Panel>
      {form({ open: !!drawer, item: drawer?.item ?? null, items: rows, onClose: () => setDrawer(null), onDone: q.reload })}
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Require>
  );
}

export const masterActions = <T extends Master>(h: { edit: (r: T) => void; toggle: (r: T) => void; canManage: boolean }, name: (r: T) => string): Column<T> => ({
  key: "actions", header: "", width: 44,
  cell: (r) => h.canManage ? <RowMenu label={t("Actions for {name}", { name: name(r) })} items={[
    { label: t("Edit"), onSelect: () => h.edit(r), hidden: r.archived },
    { label: r.archived ? t("Restore") : t("Archive"), danger: !r.archived, onSelect: () => h.toggle(r) },
  ]} /> : null,
});

export function Drawer({ open, onClose, title, formId, busy, children, onSubmit, error }: {
  open: boolean; onClose: () => void; title: string; formId: string; busy: boolean; children: React.ReactNode; onSubmit: (e: React.FormEvent) => void; error: string;
}) {
  return (
    <Overlay open={open} onClose={onClose} side="right" title={title}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form={formId} disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></>}>
      <form id={formId} className="stack" noValidate onSubmit={onSubmit}>{error && <div className="form-alert err" role="alert">{error}</div>}{children}</form>
    </Overlay>
  );
}

/** Indented label for a tree so sub-items read as children in a flat table. */
function indentOf<T extends { id: string; parentId: string | null }>(items: T[]) {
  const by = new Map(items.map((i) => [i.id, i])); const depth = (i: T, n = 0): number => (i.parentId && by.has(i.parentId) && n < 8 ? depth(by.get(i.parentId)!, n + 1) + 1 : 0);
  return (i: T) => depth(i);
}
function treeOrder<T extends { id: string; parentId: string | null; name: string }>(items: T[]): T[] {
  const kids = new Map<string | null, T[]>(); for (const i of items) { const k = i.parentId && items.some((p) => p.id === i.parentId) ? i.parentId : null; kids.set(k, [...(kids.get(k) ?? []), i]); }
  const out: T[] = []; const walk = (p: string | null) => (kids.get(p) ?? []).sort((a, b) => a.name.localeCompare(b.name)).forEach((i) => { out.push(i); walk(i.id); });
  walk(null); return out;
}
/** Parents a node may take: not itself, and not anything beneath it (the server refuses loops too). */
function parentChoices<T extends { id: string; parentId: string | null; name: string; archived: boolean }>(items: T[], self: T | null) {
  const banned = new Set<string>(); if (self) { banned.add(self.id); let grew = true; while (grew) { grew = false; for (const i of items) if (i.parentId && banned.has(i.parentId) && !banned.has(i.id)) { banned.add(i.id); grew = true; } } }
  return treeOrder(items.filter((i) => !i.archived && !banned.has(i.id))).map((i) => ({ value: i.id, label: `${"— ".repeat(indentOf(items)(i))}${i.name}` }));
}

// ───────── categories ─────────
const FIELD_TYPES = [{ value: "text", label: "Text" }, { value: "number", label: "Number" }, { value: "date", label: "Date" }, { value: "select", label: "Choice" }, { value: "bool", label: "Yes / no" }];

function CategoryForm({ open, item, items, onClose, onDone }: { open: boolean; item: AssetCategory | null; items: AssetCategory[]; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [busy, setBusy] = useState(false); const [err, setErr] = useState<Errors>({}); const [form, setForm] = useState("");
  const [f, setF] = useState({ name: "", codePrefix: "", parentId: "", life: "", maint: false, fields: [] as (CustomFieldDef & { optionsText: string })[] });
  const [seed, setSeed] = useState<string | null>(null); const key = open ? (item?.id ?? "new") : null;
  if (key !== seed) {
    setSeed(key);
    if (key) { setErr({}); setForm(""); setF(item ? { name: item.name, codePrefix: item.codePrefix, parentId: item.parentId ?? "", life: item.defaultUsefulLifeMonths?.toString() ?? "", maint: item.requiresMaintenance, fields: item.customFields.map((d) => ({ ...d, optionsText: (d.options ?? []).join(", ") })) } : { name: "", codePrefix: "", parentId: "", life: "", maint: false, fields: [] }); }
  }
  const used = (item?.assetCount ?? 0) > 0;
  const setField = (i: number, patch: Partial<CustomFieldDef & { optionsText: string }>) => setF((p) => ({ ...p, fields: p.fields.map((d, j) => (j === i ? { ...d, ...patch } : d)) }));
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Errors = {};
    if (f.name.trim().length < 2) n.name = t("Enter a name (at least 2 characters).");
    if (!/^[A-Za-z0-9]{2,6}$/.test(f.codePrefix.trim())) n.codePrefix = t("Use 2–6 letters or digits.");
    setErr(n); if (Object.keys(n).length) return;
    const body = {
      name: f.name.trim(), codePrefix: f.codePrefix.trim().toUpperCase(), parentId: f.parentId || null, defaultUsefulLifeMonths: f.life ? Number(f.life) : null, requiresMaintenance: f.maint, version: item?.version,
      customFields: f.fields.map((d) => ({ key: d.key.trim(), label: d.label.trim(), type: d.type, required: d.required, options: d.type === "select" ? d.optionsText.split(",").map((o) => o.trim()).filter(Boolean) : null })),
    };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/asset-categories/${item.id}`, body) : post("/api/asset-categories", body)), t("Category saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ name: fe.name ?? "", codePrefix: fe.codePrefix ?? "", parentId: fe.parentId ?? "" });
    setForm([r.error, fe.customFields, fe.defaultUsefulLifeMonths].filter(Boolean).join(" "));
  }
  return (
    <Drawer open={open} onClose={onClose} title={item ? t("Edit category") : t("Add Category")} formId="cat-form" busy={busy} onSubmit={submit} error={form}>
      <Field label={t("Name")} htmlFor="ct-name" required error={err.name}><TextInput id="ct-name" data-autofocus value={f.name} invalid={!!err.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
      <div className="fgrid">
        <Field label={t("Tag prefix")} htmlFor="ct-prefix" required error={err.codePrefix}>
          <TextInput id="ct-prefix" value={f.codePrefix} disabled={used} maxLength={6} invalid={!!err.codePrefix} onChange={(e) => setF({ ...f, codePrefix: e.target.value.toUpperCase() })} />
          {used && <p className="field-help">{t("Fixed because assets already use this category.")}</p>}
        </Field>
        <Field label={t("Parent category")} htmlFor="ct-parent" error={err.parentId}><SelectInput id="ct-parent" value={f.parentId} options={[{ value: "", label: t("— None —") }, ...parentChoices(items, item)]} onChange={(e) => setF({ ...f, parentId: e.target.value })} /></Field>
        <Field label={t("Default useful life (months)")} htmlFor="ct-life"><TextInput id="ct-life" type="number" min={1} max={1200} value={f.life} onChange={(e) => setF({ ...f, life: e.target.value })} /></Field>
        <Field label={t("Needs maintenance")} htmlFor="ct-maint"><label className="row" style={{ gap: 8 }}><Checkbox id="ct-maint" checked={f.maint} onChange={(e) => setF({ ...f, maint: e.target.checked })} /> {t("Yes")}</label></Field>
      </div>
      <fieldset className="fl"><legend>{t("Custom fields")}</legend>
        {f.fields.length === 0 && <p className="field-help">{t("Extra details to record for assets of this category, such as RAM or plate number.")}</p>}
        {f.fields.map((d, i) => (
          <div key={i} className="fgrid" style={{ borderTop: i ? "1px solid var(--border, #d7dde5)" : undefined, paddingTop: i ? 10 : 0, marginTop: i ? 10 : 0 }}>
            <Field label={t("Label")} htmlFor={`cf-l-${i}`}><TextInput id={`cf-l-${i}`} value={d.label} onChange={(e) => setField(i, { label: e.target.value, ...(d.key === "" || d.key === slug(d.label) ? { key: slug(e.target.value) } : {}) })} /></Field>
            <Field label={t("Type")} htmlFor={`cf-t-${i}`}><SelectInput id={`cf-t-${i}`} value={d.type} options={FIELD_TYPES.map((o) => ({ value: o.value, label: t(o.label) }))} onChange={(e) => setField(i, { type: e.target.value as CustomFieldDef["type"] })} /></Field>
            {d.type === "select" && <Field label={t("Choices (comma separated)")} htmlFor={`cf-o-${i}`} full><TextInput id={`cf-o-${i}`} value={d.optionsText} onChange={(e) => setField(i, { optionsText: e.target.value })} /></Field>}
            <Field label={t("Key")} htmlFor={`cf-k-${i}`}><TextInput id={`cf-k-${i}`} value={d.key} onChange={(e) => setField(i, { key: e.target.value })} /></Field>
            <div className="row" style={{ gap: 12, alignItems: "center" }}>
              <label className="row" style={{ gap: 6 }}><Checkbox checked={d.required} onChange={(e) => setField(i, { required: e.target.checked })} /> {t("Required")}</label>
              <Button size="sm" variant="danger-outline" type="button" aria-label={t("Remove field")} onClick={() => setF((p) => ({ ...p, fields: p.fields.filter((_, j) => j !== i) }))}><Trash2 size={14} /></Button>
            </div>
          </div>
        ))}
        <div><Button size="sm" type="button" onClick={() => setF((p) => ({ ...p, fields: [...p.fields, { key: "", label: "", type: "text", required: false, options: null, optionsText: "" }] }))}><Plus size={14} /> {t("Add field")}</Button></div>
      </fieldset>
    </Drawer>
  );
}
const slug = (s: string) => s.trim().toLowerCase().replace(/[^a-z0-9]+/g, "_").replace(/^_+|_+$/g, "").replace(/^(\d)/, "f_$1").slice(0, 40);

export function CategoriesPage() {
  return (
    <MasterShell<AssetCategory> perm="asset_master.read" title={t("Asset Categories")} description={t("Kinds of assets. The tag prefix and custom fields come from the category.")} addLabel={t("Add Category")}
      endpoint="/api/asset-categories" noun={t("Category")} emptyText={t("No categories yet")}
      notice={<div className="form-alert info" role="note" style={{ marginBottom: 14 }}><span>{t("Categories are for assets tracked one by one (each with its own tag). Consumables such as ATK, APD and mess supplies are counted by quantity in")} <Link href="/stock"><b>{t("Stock")}</b></Link>.</span></div>}
      columns={(h) => [
        { key: "name", header: t("Category"), cell: (c) => <b>{c.name}</b> },
        { key: "prefix", header: t("Tag prefix"), cell: (c) => <code>{c.codePrefix}</code> },
        { key: "fields", header: t("Custom fields"), className: "hide-sm", cell: (c) => c.customFields.length },
        { key: "n", header: t("Assets"), cell: (c) => c.assetCount },
        { key: "s", header: t("Status"), className: "hide-sm", cell: (c) => c.archived ? <Badge tone="gray">{t("Archived")}</Badge> : <Badge tone="green">{t("Active")}</Badge> },
        masterActions(h, (c) => c.name),
      ]}
      form={(s) => <CategoryForm open={s.open} item={s.item} items={s.items} onClose={s.onClose} onDone={s.onDone} />} />
  );
}

// ───────── locations ─────────
function LocationForm({ open, item, items, onClose, onDone }: { open: boolean; item: AssetLocation | null; items: AssetLocation[]; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [busy, setBusy] = useState(false); const [err, setErr] = useState<Errors>({}); const [form, setForm] = useState("");
  const [f, setF] = useState({ code: "", name: "", type: "", parentId: "" }); const [seed, setSeed] = useState<string | null>(null); const key = open ? (item?.id ?? "new") : null;
  if (key !== seed) { setSeed(key); if (key) { setErr({}); setForm(""); setF(item ? { code: item.code, name: item.name, type: item.type ?? "", parentId: item.parentId ?? "" } : { code: "", name: "", type: "", parentId: "" }); } }
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Errors = {};
    if (!/^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$/.test(f.code.trim())) n.code = t("Use letters, digits, '.', '_' or '-'.");
    if (f.name.trim().length < 2) n.name = t("Enter a name (at least 2 characters).");
    setErr(n); if (Object.keys(n).length) return;
    const body = { code: f.code.trim().toUpperCase(), name: f.name.trim(), type: f.type.trim() || null, parentId: f.parentId || null, version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/locations/${item.id}`, body) : post("/api/locations", body)), t("Location saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ code: fe.code ?? "", name: fe.name ?? "", parentId: fe.parentId ?? "" }); setForm(r.error);
  }
  return (
    <Drawer open={open} onClose={onClose} title={item ? t("Edit location") : t("Add Location")} formId="loc-form" busy={busy} onSubmit={submit} error={form}>
      <div className="fgrid">
        <Field label={t("Code")} htmlFor="lc-code" required error={err.code}><TextInput id="lc-code" data-autofocus value={f.code} invalid={!!err.code} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} /></Field>
        <Field label={t("Type")} htmlFor="lc-type"><TextInput id="lc-type" value={f.type} placeholder={t("Branch, building, floor, room…")} onChange={(e) => setF({ ...f, type: e.target.value })} /></Field>
        <Field label={t("Name")} htmlFor="lc-name" required error={err.name} full><TextInput id="lc-name" value={f.name} invalid={!!err.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
        <Field label={t("Inside")} htmlFor="lc-parent" error={err.parentId} full><SelectInput id="lc-parent" value={f.parentId} options={[{ value: "", label: t("— Top level —") }, ...parentChoices(items, item)]} onChange={(e) => setF({ ...f, parentId: e.target.value })} /></Field>
      </div>
    </Drawer>
  );
}

export function LocationsPage() {
  return (
    <MasterShell<AssetLocation> perm="asset_master.read" title={t("Locations")} description={t("Where assets are: branches, buildings, floors and rooms.")} addLabel={t("Add Location")}
      endpoint="/api/locations" noun={t("Location")} emptyText={t("No locations yet")}
      columns={(h) => [
        { key: "code", header: t("Code"), cell: (l) => <code>{l.code}</code> },
        { key: "name", header: t("Location"), cell: (l) => <b>{l.name}</b> },
        { key: "type", header: t("Type"), className: "hide-sm", cell: (l) => l.type ?? "—" },
        { key: "n", header: t("Assets"), cell: (l) => l.assetCount },
        { key: "s", header: t("Status"), className: "hide-sm", cell: (l) => l.archived ? <Badge tone="gray">{t("Archived")}</Badge> : <Badge tone="green">{t("Active")}</Badge> },
        masterActions(h, (l) => l.name),
      ]}
      form={(s) => <LocationForm open={s.open} item={s.item} items={s.items} onClose={s.onClose} onDone={s.onDone} />} />
  );
}

// ───────── cost centers ─────────
function CostCenterForm({ open, item, onClose, onDone }: { open: boolean; item: AssetCostCenter | null; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [busy, setBusy] = useState(false); const [err, setErr] = useState<Errors>({}); const [form, setForm] = useState("");
  const [f, setF] = useState({ code: "", name: "" }); const [seed, setSeed] = useState<string | null>(null); const key = open ? (item?.id ?? "new") : null;
  if (key !== seed) { setSeed(key); if (key) { setErr({}); setForm(""); setF(item ? { code: item.code, name: item.name } : { code: "", name: "" }); } }
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Errors = {};
    if (!/^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$/.test(f.code.trim())) n.code = t("Use letters, digits, '.', '_' or '-'.");
    if (f.name.trim().length < 2) n.name = t("Enter a name (at least 2 characters).");
    setErr(n); if (Object.keys(n).length) return;
    const body = { code: f.code.trim().toUpperCase(), name: f.name.trim(), version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/cost-centers/${item.id}`, body) : post("/api/cost-centers", body)), t("Cost center saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ code: fe.code ?? "", name: fe.name ?? "" }); setForm(r.error);
  }
  return (
    <Drawer open={open} onClose={onClose} title={item ? t("Edit cost center") : t("Add Cost Center")} formId="cc-form" busy={busy} onSubmit={submit} error={form}>
      <Field label={t("Code")} htmlFor="cc-code" required error={err.code}><TextInput id="cc-code" data-autofocus value={f.code} invalid={!!err.code} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} /></Field>
      <Field label={t("Name")} htmlFor="cc-name" required error={err.name}><TextInput id="cc-name" value={f.name} invalid={!!err.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
    </Drawer>
  );
}

export function CostCentersPage() {
  return (
    <MasterShell<AssetCostCenter> perm="asset_master.read" title={t("Cost Centers")} description={t("The departments or budgets that own assets.")} addLabel={t("Add Cost Center")}
      endpoint="/api/cost-centers" noun={t("Cost center")} emptyText={t("No cost centers yet")}
      columns={(h) => [
        { key: "code", header: t("Code"), cell: (c) => <code>{c.code}</code> },
        { key: "name", header: t("Cost center"), cell: (c) => <b>{c.name}</b> },
        { key: "n", header: t("Assets"), cell: (c) => c.assetCount },
        { key: "s", header: t("Status"), className: "hide-sm", cell: (c) => c.archived ? <Badge tone="gray">{t("Archived")}</Badge> : <Badge tone="green">{t("Active")}</Badge> },
        masterActions(h, (c) => c.name),
      ]}
      form={(s) => <CostCenterForm open={s.open} item={s.item} onClose={s.onClose} onDone={s.onDone} />} />
  );
}
