"use client";

import { useEffect, useState } from "react";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { get, post, put } from "@/lib/api/client";
import type { AssetListItem, HolderOption, MaintenanceSchedule, MeterView, Paged, WorkOrderDetail, WorkOrderListItem } from "@/lib/api/types";
import { meterText } from "@/components/assets/vehicle";
import { useDebounced, useQuery } from "@/lib/hooks";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

export const PRIORITIES = ["Low", "Medium", "High", "Urgent"] as const;
const PRIO_TONE: Record<string, BadgeTone> = { Low: "gray", Medium: "blue", High: "orange", Urgent: "red" };
const STATUS_TONE: Record<string, BadgeTone> = { Open: "gray", Assigned: "blue", InProgress: "orange", Completed: "green", Closed: "green", Cancelled: "gray" };
const STATUS_LABEL: Record<string, string> = { Open: "Open", Assigned: "Assigned", InProgress: "In progress", Completed: "Completed", Closed: "Closed", Cancelled: "Cancelled" };
export const PriorityBadge = ({ p }: { p: string }) => <Badge tone={PRIO_TONE[p] ?? "gray"}>{t(p)}</Badge>;
export const WoStatusBadge = ({ s, overdue }: { s: WorkOrderListItem["status"]; overdue?: boolean }) => <><Badge tone={STATUS_TONE[s]}>{t(STATUS_LABEL[s])}</Badge>{overdue && <Badge tone="red" dot={false}>{t("Overdue")}</Badge>}</>;

/** Finds an asset by typing part of its tag or name, then choosing it from the matches. */
function AssetPicker({ value, onChange, error, disabled }: { value: string; onChange: (id: string) => void; error?: string; disabled?: boolean }) {
  const [q, setQ] = useState(""); const dq = useDebounced(q, 250);
  const list = useQuery(() => get<Paged<AssetListItem>>("/api/assets", { q: dq.trim() || undefined, pageSize: 20, sort: "name" }), [dq]);
  const options = (list.data?.data ?? []).filter((a) => a.status !== "Lost" && a.status !== "Stolen").map((a) => ({ value: a.id, label: `${a.tag} · ${a.name}` }));
  return (
    <>
      <Field label={t("Find the asset")} htmlFor="wo-asset-q"><TextInput id="wo-asset-q" value={q} placeholder={t("Tag or name")} disabled={disabled} onChange={(e) => setQ(e.target.value)} /></Field>
      <Field label={t("Asset")} htmlFor="wo-asset" required error={error}>
        <SelectInput id="wo-asset" value={value} invalid={!!error} disabled={disabled} placeholder={t("Choose an asset…")} options={options} onChange={(e) => onChange(e.target.value)} />
      </Field>
    </>
  );
}

/** MNT-001 — raise a corrective work order. Opened from "+ New work order" or from an asset's page (with the asset already chosen). */
export function WorkOrderDrawer({ open, onClose, onDone, presetAsset }: { open: boolean; onClose: () => void; onDone: (id: string) => void; presetAsset?: { id: string; label: string } | null }) {
  const run = useRun(); const people = useQuery(() => (open ? get<HolderOption[]>("/api/work-orders/assignees") : Promise.resolve([] as HolderOption[])), [open]);
  const [asset, setAsset] = useState(""); const [title, setTitle] = useState(""); const [desc, setDesc] = useState(""); const [prio, setPrio] = useState("Medium"); const [due, setDue] = useState(""); const [who, setWho] = useState(""); const [steps, setSteps] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setAsset(presetAsset?.id ?? ""); setTitle(""); setDesc(""); setPrio("Medium"); setDue(""); setWho(""); setSteps(""); setErr({}); setForm(""); } }, [open, presetAsset]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (!asset) n.assetId = t("Choose the asset.");
    if (title.trim().length < 3) n.title = t("Use at least 3 characters.");
    setErr(n); if (Object.keys(n).length) return;
    setBusy(true);
    const r = await run(() => post<WorkOrderDetail>("/api/work-orders", { assetId: asset, title: title.trim(), description: desc.trim() || null, priority: prio, dueDate: due || null, assignedTo: who || null, checklist: steps.split("\n").map((s) => s.trim()).filter(Boolean) }), t("Work order created."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(r.data.id); return; }
    const fe = r.fields ?? {}; setErr({ assetId: fe.assetId ?? "", title: fe.title ?? "", priority: fe.priority ?? "", assignedTo: fe.assignedTo ?? "", dueDate: fe.dueDate ?? "" });
    setForm([r.error, fe.checklist, fe.description].filter(Boolean).join(" "));
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("New work order")} description={presetAsset?.label}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="wo-form" disabled={busy}>{busy ? t("Saving…") : t("Create")}</Button></>}>
      <form id="wo-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        {presetAsset ? <p className="field-help">{presetAsset.label}</p> : <AssetPicker value={asset} onChange={setAsset} error={err.assetId} />}
        <Field label={t("What needs doing?")} htmlFor="wo-title" required error={err.title}><TextInput id="wo-title" data-autofocus value={title} invalid={!!err.title} maxLength={200} onChange={(e) => setTitle(e.target.value)} /></Field>
        <Field label={t("Details")} htmlFor="wo-desc"><textarea id="wo-desc" rows={3} maxLength={2000} className="textarea" value={desc} onChange={(e) => setDesc(e.target.value)} /></Field>
        <div className="fgrid">
          <Field label={t("Priority")} htmlFor="wo-prio" error={err.priority}><SelectInput id="wo-prio" value={prio} options={PRIORITIES.map((p) => ({ value: p, label: t(p) }))} onChange={(e) => setPrio(e.target.value)} /></Field>
          <Field label={t("Due")} htmlFor="wo-due" error={err.dueDate}><TextInput id="wo-due" type="date" value={due} onChange={(e) => setDue(e.target.value)} /></Field>
        </div>
        <Field label={t("Assign to")} htmlFor="wo-who" error={err.assignedTo}><SelectInput id="wo-who" value={who} options={[{ value: "", label: t("— Not assigned —") }, ...(people.data ?? []).map((p) => ({ value: p.id, label: `${p.name} · ${p.email}` }))]} onChange={(e) => setWho(e.target.value)} /></Field>
        <Field label={t("Checklist (one step per line)")} htmlFor="wo-steps"><textarea id="wo-steps" rows={3} className="textarea" value={steps} onChange={(e) => setSteps(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

/** MNT-002/003 — a recurring job for one asset. Pass `item` to edit it. */
export function ScheduleDrawer({ open, onClose, onDone, item }: { open: boolean; onClose: () => void; onDone: () => void; item: MaintenanceSchedule | null }) {
  const run = useRun(); const people = useQuery(() => (open ? get<HolderOption[]>("/api/work-orders/assignees") : Promise.resolve([] as HolderOption[])), [open]);
  const [asset, setAsset] = useState(""); const [title, setTitle] = useState(""); const [every, setEvery] = useState("90"); const [lead, setLead] = useState("7"); const [first, setFirst] = useState(""); const [prio, setPrio] = useState("Medium");
  const [who, setWho] = useState(""); const [steps, setSteps] = useState(""); const [active, setActive] = useState(true);
  const [everyM, setEveryM] = useState(""); const [leadM, setLeadM] = useState(""); const [nextM, setNextM] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!open) return;
    setErr({}); setForm("");
    if (item) {
      setAsset(item.assetId); setTitle(item.title); setEvery(String(item.everyDays)); setLead(String(item.leadDays)); setFirst(item.nextDueDate); setPrio(item.priority); setWho(item.assignedTo ?? ""); setSteps(item.checklist.join("\n")); setActive(item.active);
      setEveryM(item.everyMeter ? String(item.everyMeter) : ""); setLeadM(item.everyMeter ? String(item.leadMeter) : ""); setNextM(item.nextDueMeter !== null ? String(item.nextDueMeter) : "");
    }
    else { setAsset(""); setTitle(""); setEvery("90"); setLead("7"); setFirst(""); setPrio("Medium"); setWho(""); setSteps(""); setActive(true); setEveryM(""); setLeadM(""); setNextM(""); }
  }, [open, item]);
  // the asset's meter decides whether "every so many km/hours" can be offered (it needs at least one reading)
  const meter = useQuery(() => (open && asset && !item ? get<MeterView>(`/api/assets/${asset}/meter`).catch(() => null) : Promise.resolve(null)), [open, asset, item]);
  const unit = item ? item.meterUnit : meter.data?.unit ?? "None"; const current = item ? item.meterValue : meter.data?.value ?? null;
  const unitWord = unit === "Hours" ? t("hours") : t("km");
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (!item && !asset) n.assetId = t("Choose the asset.");
    if (title.trim().length < 3) n.title = t("Use at least 3 characters.");
    if (!(Number(every) >= 1)) n.everyDays = t("Use 1–3650 days.");
    if (!item && !first) n.firstDueDate = t("Choose the first due date.");
    const em = everyM.trim() ? Number(everyM) : null; const lm = leadM.trim() ? Number(leadM) : null; const nm = nextM.trim() ? Number(nextM.replace(",", ".")) : null;
    if (em !== null && !(Number.isInteger(em) && em >= 1)) n.everyMeter = t("Use a whole number of 1 or more.");
    if (em !== null && lm !== null && !(lm >= 0 && lm < em)) n.leadMeter = t("Use 0 up to less than the interval.");
    setErr(n); if (Object.keys(n).length) return;
    const meterPart = em === null ? {} : { everyMeter: em, leadMeter: lm ?? 0, firstDueMeter: nm !== null && (!item || nm !== item.nextDueMeter || em !== item.everyMeter) ? nm : undefined };
    const body = { assetId: asset || undefined, title: title.trim(), everyDays: Number(every), leadDays: Number(lead), firstDueDate: first || undefined, priority: prio, assignedTo: who || null, checklist: steps.split("\n").map((s) => s.trim()).filter(Boolean), active, version: item?.version, ...meterPart };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/maintenance-schedules/${item.id}`, body) : post("/api/maintenance-schedules", body)), t("Schedule saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ assetId: fe.assetId ?? "", title: fe.title ?? "", everyDays: fe.everyDays ?? "", firstDueDate: fe.firstDueDate ?? "", assignedTo: fe.assignedTo ?? "", everyMeter: fe.everyMeter ?? "", leadMeter: fe.leadMeter ?? "", firstDueMeter: fe.firstDueMeter ?? "" });
    setForm([r.error, fe.leadDays, fe.checklist].filter(Boolean).join(" "));
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={item ? t("Edit schedule") : t("New schedule")} description={item ? `${item.assetTag} · ${item.assetName}` : t("A work order is raised automatically before each due date.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="sch-form" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></>}>
      <form id="sch-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        {!item && <AssetPicker value={asset} onChange={setAsset} error={err.assetId} />}
        <Field label={t("Job")} htmlFor="sch-title" required error={err.title}><TextInput id="sch-title" data-autofocus value={title} invalid={!!err.title} onChange={(e) => setTitle(e.target.value)} /></Field>
        <div className="fgrid">
          <Field label={t("Repeat every (days)")} htmlFor="sch-every" required error={err.everyDays}><TextInput id="sch-every" type="number" min={1} value={every} invalid={!!err.everyDays} onChange={(e) => setEvery(e.target.value)} /></Field>
          <Field label={t("Raise it this many days ahead")} htmlFor="sch-lead"><TextInput id="sch-lead" type="number" min={0} value={lead} onChange={(e) => setLead(e.target.value)} /></Field>
          <Field label={item ? t("Next due date") : t("First due date")} htmlFor="sch-first" required={!item} error={err.firstDueDate}><TextInput id="sch-first" type="date" value={first} onChange={(e) => setFirst(e.target.value)} /></Field>
          <Field label={t("Priority")} htmlFor="sch-prio"><SelectInput id="sch-prio" value={prio} options={PRIORITIES.map((p) => ({ value: p, label: t(p) }))} onChange={(e) => setPrio(e.target.value)} /></Field>
        </div>
        {unit !== "None" ? (
          <fieldset className="stack" style={{ border: 0, padding: 0, margin: 0 }}>
            <legend className="field-help">{t("Also by the meter (optional): the work is raised by whichever comes first. Meter now: {v}.", { v: meterText(current, unit) })}</legend>
            <div className="fgrid">
              <Field label={t("Or every ({unit})", { unit: unitWord })} htmlFor="sch-em" error={err.everyMeter}><TextInput id="sch-em" type="number" min={1} value={everyM} invalid={!!err.everyMeter} onChange={(e) => setEveryM(e.target.value)} placeholder="5000" /></Field>
              <Field label={t("Raise it this many {unit} ahead", { unit: unitWord })} htmlFor="sch-lm" error={err.leadMeter}><TextInput id="sch-lm" type="number" min={0} value={leadM} invalid={!!err.leadMeter} onChange={(e) => setLeadM(e.target.value)} placeholder="500" /></Field>
              {everyM.trim() !== "" && <Field label={t("Next due at ({unit})", { unit: unitWord })} htmlFor="sch-nm" error={err.firstDueMeter} hint={t("Leave empty to count from the current reading.")}><TextInput id="sch-nm" inputMode="decimal" value={nextM} invalid={!!err.firstDueMeter} onChange={(e) => setNextM(e.target.value)} /></Field>}
            </div>
          </fieldset>
        ) : (asset || item) && <p className="field-help">{t("To also schedule by km or hours, record a meter reading on the asset first.")}</p>}
        <Field label={t("Assign to")} htmlFor="sch-who" error={err.assignedTo}><SelectInput id="sch-who" value={who} options={[{ value: "", label: t("— Not assigned —") }, ...(people.data ?? []).map((p) => ({ value: p.id, label: `${p.name} · ${p.email}` }))]} onChange={(e) => setWho(e.target.value)} /></Field>
        <Field label={t("Checklist (one step per line)")} htmlFor="sch-steps"><textarea id="sch-steps" rows={4} className="textarea" value={steps} onChange={(e) => setSteps(e.target.value)} /></Field>
        {item && <label className="row" style={{ gap: 8 }}><input type="checkbox" className="cb" checked={active} onChange={(e) => setActive(e.target.checked)} /> {t("Active")}</label>}
      </form>
    </Overlay>
  );
}

/** Small prompt used by Complete, Cancel and Add cost on the work order page. */
export function ActionDrawer({ open, onClose, title, children, submitLabel, onSubmit, busy, error }: {
  open: boolean; onClose: () => void; title: string; children: React.ReactNode; submitLabel: string; onSubmit: () => void; busy: boolean; error: string;
}) {
  return (
    <Overlay open={open} onClose={onClose} side="right" title={title}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="act-form" disabled={busy}>{busy ? t("Saving…") : submitLabel}</Button></>}>
      <form id="act-form" className="stack" noValidate onSubmit={(e) => { e.preventDefault(); onSubmit(); }}>{error && <div className="form-alert err" role="alert">{error}</div>}{children}</form>
    </Overlay>
  );
}
