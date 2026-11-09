"use client";

import { useState } from "react";
import { Badge } from "@/components/ui/badge";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { Drawer, MasterShell, masterActions, type Errors } from "@/components/assets/master-data";
import { get, post, put } from "@/lib/api/client";
import type { AssetCategory, AssetModelRow, AssetVendor } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

// ───────── vendors ─────────
function VendorForm({ open, item, onClose, onDone }: { open: boolean; item: AssetVendor | null; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [busy, setBusy] = useState(false); const [err, setErr] = useState<Errors>({}); const [form, setForm] = useState("");
  const blank = { name: "", contactName: "", email: "", phone: "", taxId: "", notes: "" };
  const [f, setF] = useState(blank); const [seed, setSeed] = useState<string | null>(null); const key = open ? (item?.id ?? "new") : null;
  if (key !== seed) { setSeed(key); if (key) { setErr({}); setForm(""); setF(item ? { name: item.name, contactName: item.contactName ?? "", email: item.email ?? "", phone: item.phone ?? "", taxId: item.taxId ?? "", notes: item.notes ?? "" } : blank); } }
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    if (f.name.trim().length < 2) { setErr({ name: t("Enter a name (at least 2 characters).") }); return; }
    const body = { name: f.name.trim(), contactName: f.contactName.trim() || null, email: f.email.trim() || null, phone: f.phone.trim() || null, taxId: f.taxId.trim() || null, notes: f.notes.trim() || null, version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/vendors/${item.id}`, body) : post("/api/vendors", body)), t("Vendor saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ name: fe.name ?? "", email: fe.email ?? "" }); setForm(r.error);
  }
  return (
    <Drawer open={open} onClose={onClose} title={item ? t("Edit vendor") : t("Add Vendor")} formId="vendor-form" busy={busy} onSubmit={submit} error={form}>
      <Field label={t("Name")} htmlFor="vn-name" required error={err.name}><TextInput id="vn-name" data-autofocus value={f.name} invalid={!!err.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
      <div className="fgrid">
        <Field label={t("Contact person")} htmlFor="vn-contact"><TextInput id="vn-contact" value={f.contactName} onChange={(e) => setF({ ...f, contactName: e.target.value })} /></Field>
        <Field label={t("Email")} htmlFor="vn-email" error={err.email}><TextInput id="vn-email" type="email" value={f.email} invalid={!!err.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
        <Field label={t("Phone")} htmlFor="vn-phone"><TextInput id="vn-phone" value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
        <Field label={t("Tax ID (NPWP)")} htmlFor="vn-tax"><TextInput id="vn-tax" value={f.taxId} onChange={(e) => setF({ ...f, taxId: e.target.value })} /></Field>
      </div>
      <Field label={t("Notes")} htmlFor="vn-notes"><textarea id="vn-notes" rows={3} maxLength={1000} className="textarea" value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
    </Drawer>
  );
}

export function VendorsPage() {
  return (
    <MasterShell<AssetVendor> perm="asset_master.read" title={t("Vendors")} description={t("Who assets are bought from or serviced by.")} addLabel={t("Add Vendor")}
      endpoint="/api/vendors" noun={t("Vendor")} emptyText={t("No vendors yet")}
      columns={(h) => [
        { key: "name", header: t("Vendor"), cell: (v) => <><b>{v.name}</b>{v.contactName && <small className="sub">{v.contactName}</small>}</> },
        { key: "email", header: t("Email"), className: "hide-sm", cell: (v) => v.email ?? "—" }, { key: "phone", header: t("Phone"), className: "hide-md", cell: (v) => v.phone ?? "—" },
        { key: "n", header: t("Assets"), cell: (v) => v.assetCount },
        { key: "s", header: t("Status"), className: "hide-sm", cell: (v) => v.archived ? <Badge tone="gray">{t("Archived")}</Badge> : <Badge tone="green">{t("Active")}</Badge> },
        masterActions(h, (v) => v.name),
      ]}
      form={(s) => <VendorForm open={s.open} item={s.item} onClose={s.onClose} onDone={s.onDone} />} />
  );
}

// ───────── models ─────────
function ModelForm({ open, item, onClose, onDone }: { open: boolean; item: AssetModelRow | null; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [busy, setBusy] = useState(false); const [err, setErr] = useState<Errors>({}); const [form, setForm] = useState("");
  const cats = useQuery(() => (open ? get<AssetCategory[]>("/api/asset-categories") : Promise.resolve([] as AssetCategory[])), [open]);
  const blank = { categoryId: "", brand: "", name: "", notes: "" };
  const [f, setF] = useState(blank); const [seed, setSeed] = useState<string | null>(null); const key = open ? (item?.id ?? "new") : null;
  if (key !== seed) { setSeed(key); if (key) { setErr({}); setForm(""); setF(item ? { categoryId: item.categoryId, brand: item.brand, name: item.name, notes: item.notes ?? "" } : blank); } }
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Errors = {};
    if (!f.categoryId) n.categoryId = t("Choose a category.");
    if (f.brand.trim().length < 2) n.brand = t("Enter a brand (at least 2 characters).");
    if (!f.name.trim()) n.name = t("Enter the model name.");
    setErr(n); if (Object.keys(n).length) return;
    const body = { categoryId: f.categoryId, brand: f.brand.trim(), name: f.name.trim(), notes: f.notes.trim() || null, version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/asset-models/${item.id}`, body) : post("/api/asset-models", body)), t("Model saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ categoryId: fe.categoryId ?? "", brand: fe.brand ?? "", name: fe.name ?? "" }); setForm(r.error);
  }
  return (
    <Drawer open={open} onClose={onClose} title={item ? t("Edit model") : t("Add Model")} formId="model-form" busy={busy} onSubmit={submit} error={form}>
      <Field label={t("Category")} htmlFor="md-cat" required error={err.categoryId}><SelectInput id="md-cat" value={f.categoryId} invalid={!!err.categoryId} placeholder={t("Choose a category…")} options={(cats.data ?? []).filter((c) => !c.archived).map((c) => ({ value: c.id, label: c.name }))} onChange={(e) => setF({ ...f, categoryId: e.target.value })} /></Field>
      <div className="fgrid">
        <Field label={t("Brand")} htmlFor="md-brand" required error={err.brand}><TextInput id="md-brand" value={f.brand} invalid={!!err.brand} onChange={(e) => setF({ ...f, brand: e.target.value })} /></Field>
        <Field label={t("Model")} htmlFor="md-name" required error={err.name}><TextInput id="md-name" value={f.name} invalid={!!err.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
      </div>
      <Field label={t("Notes")} htmlFor="md-notes"><textarea id="md-notes" rows={3} maxLength={1000} className="textarea" value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
    </Drawer>
  );
}

export function ModelsPage() {
  return (
    <MasterShell<AssetModelRow> perm="asset_master.read" title={t("Models")} description={t("Makes and models, so similar assets are entered the same way.")} addLabel={t("Add Model")}
      endpoint="/api/asset-models" noun={t("Model")} emptyText={t("No models yet")}
      columns={(h) => [
        { key: "m", header: t("Model"), cell: (m) => <b>{m.brand} {m.name}</b> }, { key: "c", header: t("Category"), className: "hide-sm", cell: (m) => m.categoryName },
        { key: "n", header: t("Assets"), cell: (m) => m.assetCount },
        { key: "s", header: t("Status"), className: "hide-sm", cell: (m) => m.archived ? <Badge tone="gray">{t("Archived")}</Badge> : <Badge tone="green">{t("Active")}</Badge> },
        masterActions(h, (m) => `${m.brand} ${m.name}`),
      ]}
      form={(s) => <ModelForm open={s.open} item={s.item} onClose={s.onClose} onDone={s.onDone} />} />
  );
}
