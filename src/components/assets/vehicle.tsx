"use client";

import { useEffect, useState } from "react";
import { Gauge, Plus } from "lucide-react";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Checkbox, Field, SelectInput, TextInput } from "@/components/ui/field";
import { Panel } from "@/components/ui/card";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get, post, put } from "@/lib/api/client";
import type { MeterUnit, MeterView, ReadingRecorded, RenewalItem, RenewalKind } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { useToast } from "@/lib/toast";
import { t } from "@/i18n";

// ───────── meter (odometer / hour meter) ─────────

/** "12,650 km" / "1,250.5 hours", in the reader's number format. */
export function meterText(value: number | null | undefined, unit: MeterUnit | string) {
  if (value === null || value === undefined) return "—";
  const n = new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 }).format(value);
  return unit === "Hours" ? t("{n} hours", { n }) : t("{n} km", { n });
}

/** The asset's odometer or hour meter: the latest reading, the ones before it, and a button to record a new one. */
export function MeterPanel({ assetId, archived, refreshKey, onChanged }: { assetId: string; archived: boolean; refreshKey: number; onChanged?: () => void }) {
  const [tick, setTick] = useState(0); const [open, setOpen] = useState(false);
  const q = useQuery(() => get<MeterView>(`/api/assets/${assetId}/meter`), [assetId, refreshKey, tick]);
  const m = q.data; const can = !!m?.canRecord && !archived;
  return (
    <Panel title={t("Meter")} description={t("Odometer (km) or hour meter. Services can be scheduled by it, and the holder can record it too.")}
      actions={can ? <Button size="sm" onClick={() => setOpen(true)}><Gauge size={14} /> {t("Record reading")}</Button> : undefined}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !m ? <SkeletonRows rows={1} /> : m.unit === "None"
        ? <p className="muted">{t("No meter readings yet. The first reading sets whether it counts km or hours.")}</p>
        : (
          <>
            <div><b style={{ fontSize: 20 }}>{meterText(m.value, m.unit)}</b>{m.readAt && <small className="sub" style={{ display: "block" }}>{t("Read {date}", { date: fmtDateTime(m.readAt) })}</small>}</div>
            {m.readings.length > 1 && (
              <details style={{ marginTop: 12 }}>
                <summary>{t("Earlier readings ({n})", { n: m.readings.length - 1 })}</summary>
                <ul className="mini-list">{m.readings.slice(1).map((r) => (
                  <li key={r.id}><div><strong>{meterText(r.value, r.unit)}</strong><small>{fmtDateTime(r.readAt)}{r.byName ? ` · ${r.byName}` : ""}{r.note ? ` · ${r.note}` : ""}</small></div>{r.meterReplaced && <Badge tone="orange">{t("Meter replaced")}</Badge>}</li>
                ))}</ul>
              </details>
            )}
          </>
        )}
      <ReadingDrawer open={open} assetId={assetId} unit={m?.unit ?? "None"} current={m?.value ?? null} onClose={() => setOpen(false)} onDone={() => { setTick((n) => n + 1); onChanged?.(); }} />
    </Panel>
  );
}

/** Record one reading. Used on the asset page and from "My Assets" by whoever holds the vehicle. */
export function ReadingDrawer({ open, assetId, label, unit, current, onClose, onDone }: {
  open: boolean; assetId: string; label?: string; unit: MeterUnit | string; current: number | null; onClose: () => void; onDone: (r: ReadingRecorded) => void;
}) {
  const run = useRun(); const { notify } = useToast();
  const [value, setValue] = useState(""); const [newUnit, setNewUnit] = useState<MeterUnit>("Km"); const [replaced, setReplaced] = useState(false); const [note, setNote] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setValue(""); setNewUnit("Km"); setReplaced(false); setNote(""); setErr({}); setForm(""); } }, [open]);
  const first = unit === "None";
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const v = Number(value.replace(",", "."));
    const n: Record<string, string> = {};
    if (!value.trim() || !Number.isFinite(v) || v < 0) n.value = t("Enter the reading: a number from 0 to 99,999,999.");
    else if (current !== null && v < current && !replaced) n.value = t("The meter last showed {v}. A lower reading is only accepted when the meter was replaced.", { v: meterText(current, unit) });
    if (replaced && note.trim().length < 3) n.note = t("Say what happened to the meter (at least 3 characters).");
    setErr(n); if (Object.keys(n).length) return;
    setBusy(true);
    const r = await run(() => post<ReadingRecorded>(`/api/assets/${assetId}/meter`, { value: v, unit: first ? newUnit : undefined, meterReplaced: replaced || undefined, note: note.trim() || undefined }), undefined, { silent: true });
    setBusy(false);
    if (!r.ok) { const fe = r.fields ?? {}; setErr({ value: fe.value ?? "", note: fe.note ?? "", unit: fe.unit ?? "" }); setForm(fe.value || fe.note || fe.unit ? "" : (fe.readAt ?? r.error)); return; }
    notify("success", r.data.workOrdersCreated > 0 ? t("Reading saved. A service is due, so a work order was raised.") : t("Reading saved."));
    onClose(); onDone(r.data);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Record reading")} description={label}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="meter-form" disabled={busy}>{busy ? t("Saving…") : t("Save reading")}</Button></>}>
      <form id="meter-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        {first && (
          <Field label={t("The meter counts")} htmlFor="mt-unit" error={err.unit}>
            <SelectInput id="mt-unit" value={newUnit} options={[{ value: "Km", label: t("Kilometres (odometer)") }, { value: "Hours", label: t("Hours (hour meter)") }]} onChange={(e) => setNewUnit(e.target.value as MeterUnit)} />
          </Field>
        )}
        <Field label={first ? t("Reading") : unit === "Hours" ? t("Reading (hours)") : t("Reading (km)")} htmlFor="mt-value" required error={err.value}>
          <TextInput id="mt-value" data-autofocus inputMode="decimal" autoComplete="off" value={value} invalid={!!err.value} onChange={(e) => setValue(e.target.value)} placeholder={current !== null ? String(current) : "12500"} />
        </Field>
        {current !== null && <p className="field-help">{t("Last reading: {v}", { v: meterText(current, unit) })}</p>}
        {!first && <label className="row" style={{ gap: 8 }}><Checkbox checked={replaced} onChange={(e) => setReplaced(e.target.checked)} /> {t("The meter was replaced or reset")}</label>}
        {(replaced || !first) && (
          <Field label={replaced ? t("What happened") : t("Note (optional)")} htmlFor="mt-note" required={replaced} error={err.note}>
            <TextInput id="mt-note" value={note} maxLength={500} invalid={!!err.note} onChange={(e) => setNote(e.target.value)} />
          </Field>
        )}
      </form>
    </Overlay>
  );
}

// ───────── documents with an end date ─────────

export const RENEWAL_KINDS: RenewalKind[] = ["Registration", "RoadTax", "Inspection", "Insurance", "Permit", "Other"];
const KIND_LABEL: Record<RenewalKind, string> = {
  Registration: "Vehicle registration (STNK)", RoadTax: "Annual vehicle tax", Inspection: "Roadworthiness test (KIR)", Insurance: "Insurance", Permit: "Permit or licence", Other: "Other document",
};
export const renewalLabel = (kind: RenewalKind | string, title?: string | null) => title || t(KIND_LABEL[kind as RenewalKind] ?? kind);

const STATE: Record<RenewalItem["state"], { tone: BadgeTone; label: string }> = { Expired: { tone: "red", label: "Expired" }, DueSoon: { tone: "orange", label: "Renew soon" }, Ok: { tone: "green", label: "Valid" } };
export function RenewalStateBadge({ item }: { item: Pick<RenewalItem, "state" | "daysLeft"> }) {
  const s = STATE[item.state];
  const hint = item.state === "Expired" ? t("{n} days ago", { n: -item.daysLeft }) : item.daysLeft === 0 ? t("today") : t("in {n} days", { n: item.daysLeft });
  return <span className="row" style={{ gap: 6 }}><Badge tone={s.tone}>{t(s.label)}</Badge><small className="muted">{hint}</small></span>;
}

/** STNK, vehicle tax, KIR, insurance and permits on one asset: when each ends, and the buttons to add, renew or remove. */
export function RenewalsPanel({ assetId, assetLabel, canEdit, refreshKey, onChanged }: { assetId: string; assetLabel: string; canEdit: boolean; refreshKey: number; onChanged?: () => void }) {
  const run = useRun(); const [tick, setTick] = useState(0);
  const q = useQuery(() => get<RenewalItem[]>(`/api/assets/${assetId}/renewals`), [assetId, refreshKey, tick]);
  const [edit, setEdit] = useState<RenewalItem | "new" | null>(null); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const done = () => { setTick((n) => n + 1); onChanged?.(); };
  const remove = (r: RenewalItem) => setConfirm({
    title: t("Remove {name}?", { name: renewalLabel(r.kind, r.title) }), danger: true, confirmLabel: t("Remove"), reasonLabel: t("Reason (required)"), reasonMin: 3,
    body: <>{t("It stops being reminded. The asset's history keeps a note that it was removed.")}</>,
    onConfirm: async (reason) => { if ((await run(() => post(`/api/assets/${assetId}/renewals/${r.id}/remove`, { reason }), t("Document removed."))).ok) done(); },
  });
  return (
    <Panel title={t("Documents & renewals")} description={t("STNK, vehicle tax, KIR, insurance and permits. The people who manage assets and the holder are reminded before each one ends.")}
      actions={canEdit ? <Button size="sm" onClick={() => setEdit("new")}><Plus size={14} /> {t("Add document")}</Button> : undefined}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !q.data ? <SkeletonRows rows={2} /> : q.data.length === 0
        ? <p className="muted">{t("No documents with an end date yet.")}</p>
        : <ul className="mini-list">{q.data.map((r) => (
            <li key={r.id}>
              <div><strong>{renewalLabel(r.kind, r.title)}{r.number ? ` · ${r.number}` : ""}</strong><small>{t("Ends {date}", { date: fmtDate(r.expiresOn) })}{r.notes ? ` · ${r.notes}` : ""}</small></div>
              <span className="row" style={{ gap: 8 }}>
                <RenewalStateBadge item={r} />
                {canEdit && <Button size="sm" onClick={() => setEdit(r)}>{r.state === "Ok" ? t("Edit") : t("Renew")}</Button>}
                {canEdit && <Button size="sm" variant="danger-outline" onClick={() => remove(r)}>{t("Remove")}</Button>}
              </span>
            </li>
          ))}</ul>}
      <RenewalDrawer open={edit !== null} assetId={assetId} assetLabel={assetLabel} item={edit === "new" ? null : edit} onClose={() => setEdit(null)} onDone={done} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Panel>
  );
}

function RenewalDrawer({ open, assetId, assetLabel, item, onClose, onDone }: { open: boolean; assetId: string; assetLabel: string; item: RenewalItem | null; onClose: () => void; onDone: () => void }) {
  const run = useRun();
  const [kind, setKind] = useState<RenewalKind>("Registration"); const [title, setTitle] = useState(""); const [number, setNumber] = useState(""); const [ends, setEnds] = useState(""); const [remind, setRemind] = useState("30"); const [notes, setNotes] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!open) return;
    setErr({}); setForm("");
    if (item) { setKind(item.kind); setTitle(item.title ?? ""); setNumber(item.number ?? ""); setEnds(item.expiresOn); setRemind(String(item.remindDaysBefore)); setNotes(item.notes ?? ""); }
    else { setKind("Registration"); setTitle(""); setNumber(""); setEnds(""); setRemind("30"); setNotes(""); }
  }, [open, item]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (kind === "Other" && title.trim().length < 2) n.title = t("Name the document (at least 2 characters).");
    if (!ends) n.expiresOn = t("Choose the date it expires.");
    if (!(Number(remind) >= 0 && Number(remind) <= 365)) n.remindDaysBefore = t("Use 0–365 days.");
    setErr(n); if (Object.keys(n).length) return;
    const body = { kind, title: title.trim() || null, number: number.trim() || null, expiresOn: ends, remindDaysBefore: Number(remind), notes: notes.trim() || null, version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put(`/api/assets/${assetId}/renewals/${item.id}`, body) : post(`/api/assets/${assetId}/renewals`, body)), item ? t("Document saved.") : t("Document added."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    const fe = r.fields ?? {}; setErr({ kind: fe.kind ?? "", title: fe.title ?? "", number: fe.number ?? "", expiresOn: fe.expiresOn ?? "", remindDaysBefore: fe.remindDaysBefore ?? "" });
    setForm([r.error, fe.notes].filter(Boolean).join(" "));
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={item ? (item.state === "Ok" ? t("Edit document") : t("Renew document")) : t("Add document")} description={assetLabel}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="renewal-form" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></>}>
      <form id="renewal-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        {item && item.state !== "Ok" && <p className="field-help">{t("To renew, enter the new end date. The old date stays in the asset's history.")}</p>}
        <Field label={t("Document")} htmlFor="rn-kind" required error={err.kind}>
          <SelectInput id="rn-kind" data-autofocus value={kind} options={RENEWAL_KINDS.map((k) => ({ value: k, label: t(KIND_LABEL[k]) }))} onChange={(e) => setKind(e.target.value as RenewalKind)} />
        </Field>
        {(kind === "Other" || kind === "Permit" || title) && (
          <Field label={kind === "Other" ? t("Name") : t("Name (optional)")} htmlFor="rn-title" required={kind === "Other"} error={err.title}>
            <TextInput id="rn-title" value={title} maxLength={120} invalid={!!err.title} onChange={(e) => setTitle(e.target.value)} placeholder={kind === "Permit" ? t("e.g. Genset operating permit") : undefined} />
          </Field>
        )}
        <div className="fgrid">
          <Field label={kind === "Registration" || kind === "RoadTax" ? t("Plate number") : t("Document number")} htmlFor="rn-number" error={err.number}>
            <TextInput id="rn-number" value={number} maxLength={80} invalid={!!err.number} onChange={(e) => setNumber(e.target.value)} placeholder={kind === "Registration" || kind === "RoadTax" ? "B 1234 XYZ" : undefined} />
          </Field>
          <Field label={t("Valid until")} htmlFor="rn-ends" required error={err.expiresOn}><TextInput id="rn-ends" type="date" value={ends} invalid={!!err.expiresOn} onChange={(e) => setEnds(e.target.value)} /></Field>
          <Field label={t("Remind this many days before")} htmlFor="rn-remind" error={err.remindDaysBefore}><TextInput id="rn-remind" type="number" min={0} max={365} value={remind} invalid={!!err.remindDaysBefore} onChange={(e) => setRemind(e.target.value)} /></Field>
        </div>
        <Field label={t("Notes")} htmlFor="rn-notes"><textarea id="rn-notes" rows={3} maxLength={1000} className="textarea" value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}
