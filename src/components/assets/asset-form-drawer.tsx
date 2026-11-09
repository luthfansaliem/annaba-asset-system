"use client";

import { useEffect, useMemo, useState } from "react";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { STATUS_OPTIONS } from "./asset-status";
import { get, post, put } from "@/lib/api/client";
import type { AssetCategory, AssetCostCenter, AssetDetail, AssetLocation } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useRun } from "@/lib/use-run";
import { useToast } from "@/lib/toast";
import { t } from "@/i18n";

type Form = {
  name: string; categoryId: string; serialNo: string; status: string; locationId: string; costCenterId: string;
  acquisitionDate: string; acquisitionCost: string; currency: string; warrantyUntil: string; notes: string; custom: Record<string, string | boolean>;
};
const blank: Form = { name: "", categoryId: "", serialNo: "", status: "InStock", locationId: "", costCenterId: "", acquisitionDate: "", acquisitionCost: "", currency: "IDR", warrantyUntil: "", notes: "", custom: {} };

const fromAsset = (a: AssetDetail): Form => ({
  name: a.name, categoryId: a.categoryId, serialNo: a.serialNo ?? "", status: a.status, locationId: a.locationId ?? "", costCenterId: a.costCenterId ?? "",
  acquisitionDate: a.acquisitionDate ?? "", acquisitionCost: a.acquisitionCost === undefined ? "" : String(a.acquisitionCost), currency: a.currency, warrantyUntil: a.warrantyUntil ?? "", notes: a.notes ?? "",
  custom: Object.fromEntries(Object.entries(a.customFields).map(([k, v]) => [k, typeof v === "boolean" ? v : String(v)])),
});

/** Path label for a tree ("Head office › Floor 2 › Room 3"), so same-named rooms stay distinguishable in a flat select. */
function paths<T extends { id: string; parentId: string | null; name: string }>(items: T[]) {
  const by = new Map(items.map((i) => [i.id, i]));
  const label = (i: T, depth = 0): string => (i.parentId && by.has(i.parentId) && depth < 8 ? `${label(by.get(i.parentId)!, depth + 1)} › ${i.name}` : i.name);
  return items.map((i) => ({ value: i.id, label: label(i) })).sort((a, b) => a.label.localeCompare(b.label));
}

/** AST-001 / AST-004 — opened from "+ Add Asset" on the register and "Edit" on the detail page. Pass `asset` to edit. */
export function AssetFormDrawer({ open, onClose, onDone, asset }: { open: boolean; onClose: () => void; onDone: (a: AssetDetail) => void; asset?: AssetDetail }) {
  const run = useRun(); const { notify } = useToast(); const { can } = useAuth(); const canCost = can("assets.view_cost");
  const [f, setF] = useState<Form>(blank); const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const [cats, setCats] = useState<AssetCategory[]>([]); const [locs, setLocs] = useState<AssetLocation[]>([]); const [ccs, setCcs] = useState<AssetCostCenter[]>([]);

  useEffect(() => {
    if (!open) return;
    setF(asset ? fromAsset(asset) : blank); setErr({}); setForm("");
    Promise.all([get<AssetCategory[]>("/api/asset-categories"), get<AssetLocation[]>("/api/locations"), get<AssetCostCenter[]>("/api/cost-centers")])
      .then(([c, l, k]) => { setCats(c); setLocs(l); setCcs(k); }).catch(() => setForm(t("Could not load categories, locations and cost centers.")));
  }, [open, asset]);

  const cat = cats.find((c) => c.id === f.categoryId);
  const catOptions = useMemo(() => paths(cats), [cats]);
  const locOptions = useMemo(() => paths(locs), [locs]);
  const set = <K extends keyof Form>(k: K, v: Form[K]) => setF((p) => ({ ...p, [k]: v }));
  const setCustom = (k: string, v: string | boolean) => setF((p) => ({ ...p, custom: { ...p.custom, [k]: v } }));

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (f.name.trim().length < 2) n.name = t("Enter a name (at least 2 characters).");
    if (!f.categoryId) n.categoryId = t("Choose a category.");
    if (f.acquisitionCost !== "" && !(Number(f.acquisitionCost) >= 0)) n.acquisitionCost = t("Enter a positive amount.");
    for (const d of cat?.customFields ?? []) if (d.required && (f.custom[d.key] === undefined || f.custom[d.key] === "")) n[`cf_${d.key}`] = t("{label} is required.", { label: d.label });
    setErr(n); if (Object.keys(n).length) return;

    const customFields: Record<string, unknown> = {};
    for (const d of cat?.customFields ?? []) {
      const v = f.custom[d.key];
      if (v === undefined || v === "") continue;
      customFields[d.key] = d.type === "number" ? Number(v) : v;
    }
    const body = {
      name: f.name.trim(), categoryId: f.categoryId, serialNo: f.serialNo.trim() || null, status: f.status, locationId: f.locationId || null, costCenterId: f.costCenterId || null,
      acquisitionDate: f.acquisitionDate || null, acquisitionCost: canCost && f.acquisitionCost !== "" ? Number(f.acquisitionCost) : null, currency: f.currency.trim().toUpperCase() || "IDR",
      warrantyUntil: f.warrantyUntil || null, notes: f.notes.trim() || null, customFields, version: asset?.version,
    };
    setBusy(true);
    const r = await run(() => (asset ? put<AssetDetail>(`/api/assets/${asset.id}`, body) : post<AssetDetail>("/api/assets", body)), asset ? t("Asset saved.") : undefined, { silent: true });
    setBusy(false);
    if (r.ok) { if (!asset) notify("success", t("Asset {tag} registered.", { tag: r.data.tag })); onClose(); onDone(r.data); return; }
    const fe = r.fields ?? {}; const known = ["name", "categoryId", "serialNo", "status", "locationId", "costCenterId", "acquisitionDate", "acquisitionCost", "currency", "warrantyUntil", "notes"];
    setErr(Object.fromEntries(known.filter((k) => fe[k]).map((k) => [k, fe[k]])));
    const other = Object.entries(fe).filter(([k]) => !known.includes(k)).map(([, v]) => v);
    setForm(other.length ? `${r.error} ${other.join(" ")}` : r.error);
  }

  return (
    <Overlay open={open} onClose={onClose} side="right" title={asset ? t("Edit asset") : t("Add Asset")}
      description={asset ? asset.tag : t("The asset tag is assigned automatically when you save.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="asset-form" disabled={busy}>{busy ? t("Saving…") : asset ? t("Save changes") : t("Register asset")}</Button></>}>
      <form id="asset-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Name")} htmlFor="as-name" required error={err.name}><TextInput id="as-name" data-autofocus value={f.name} invalid={!!err.name} maxLength={200} onChange={(e) => set("name", e.target.value)} /></Field>
        <div className="fgrid">
          <Field label={t("Category")} htmlFor="as-cat" required error={err.categoryId}>
            <SelectInput id="as-cat" value={f.categoryId} invalid={!!err.categoryId} placeholder={t("Choose a category…")} options={catOptions} onChange={(e) => setF((p) => ({ ...p, categoryId: e.target.value, custom: {} }))} />
          </Field>
          <Field label={t("Status")} htmlFor="as-status" error={err.status}>
            <SelectInput id="as-status" value={f.status} options={STATUS_OPTIONS.map((o) => ({ value: o.value, label: t(o.label) }))} onChange={(e) => set("status", e.target.value)} />
          </Field>
          <Field label={t("Serial number")} htmlFor="as-serial" error={err.serialNo}><TextInput id="as-serial" value={f.serialNo} maxLength={120} onChange={(e) => set("serialNo", e.target.value)} /></Field>
          <Field label={t("Location")} htmlFor="as-loc" error={err.locationId}>
            <SelectInput id="as-loc" value={f.locationId} options={[{ value: "", label: t("— None —") }, ...locOptions]} onChange={(e) => set("locationId", e.target.value)} />
          </Field>
          <Field label={t("Cost center")} htmlFor="as-cc" error={err.costCenterId} full>
            <SelectInput id="as-cc" value={f.costCenterId} options={[{ value: "", label: t("— None —") }, ...ccs.map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))]} onChange={(e) => set("costCenterId", e.target.value)} />
          </Field>
          <Field label={t("Acquisition date")} htmlFor="as-acq" error={err.acquisitionDate}><TextInput id="as-acq" type="date" value={f.acquisitionDate} onChange={(e) => set("acquisitionDate", e.target.value)} /></Field>
          <Field label={t("Warranty until")} htmlFor="as-war" error={err.warrantyUntil}><TextInput id="as-war" type="date" value={f.warrantyUntil} onChange={(e) => set("warrantyUntil", e.target.value)} /></Field>
          {canCost && <>
            <Field label={t("Acquisition cost")} htmlFor="as-cost" error={err.acquisitionCost}><TextInput id="as-cost" inputMode="decimal" value={f.acquisitionCost} invalid={!!err.acquisitionCost} onChange={(e) => set("acquisitionCost", e.target.value)} /></Field>
            <Field label={t("Currency")} htmlFor="as-cur" error={err.currency}><TextInput id="as-cur" value={f.currency} maxLength={3} onChange={(e) => set("currency", e.target.value.toUpperCase())} /></Field>
          </>}
        </div>
        {cat && cat.customFields.length > 0 && (
          <fieldset className="fl"><legend>{t("Details for {category}", { category: cat.name })}</legend>
            <div className="fgrid">
              {cat.customFields.map((d) => {
                const id = `as-cf-${d.key}`; const v = f.custom[d.key];
                return (
                  <Field key={d.key} label={d.label} htmlFor={id} required={d.required} error={err[`cf_${d.key}`]}>
                    {d.type === "select" ? <SelectInput id={id} value={String(v ?? "")} options={[{ value: "", label: t("— None —") }, ...(d.options ?? []).map((o) => ({ value: o, label: o }))]} onChange={(e) => setCustom(d.key, e.target.value)} />
                      : d.type === "bool" ? <SelectInput id={id} value={v === undefined ? "" : String(v)} options={[{ value: "", label: t("— None —") }, { value: "true", label: t("Yes") }, { value: "false", label: t("No") }]} onChange={(e) => setCustom(d.key, e.target.value === "" ? "" : e.target.value === "true")} />
                      : <TextInput id={id} type={d.type === "number" ? "number" : d.type === "date" ? "date" : "text"} value={String(v ?? "")} onChange={(e) => setCustom(d.key, e.target.value)} />}
                  </Field>
                );
              })}
            </div>
          </fieldset>
        )}
        <Field label={t("Notes")} htmlFor="as-notes" error={err.notes}><textarea id="as-notes" rows={3} maxLength={2000} className="textarea" value={f.notes} onChange={(e) => set("notes", e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}
