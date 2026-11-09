"use client";

import { useListView } from "@/lib/list-view";
import { ListBar, ListPager } from "@/components/data/list-view";
import { useEffect, useState } from "react";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { Panel } from "@/components/ui/card";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { EmptyState } from "@/components/data/empty-state";
import { get, post } from "@/lib/api/client";
import Link from "next/link";
import type { AssetCostCenter, AssetDetail, AssetLocation, AssignmentItem, HolderOption } from "@/lib/api/types";
import { useDebounced, useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const CONDITIONS = [{ value: "Good", label: "Good" }, { value: "Fair", label: "Fair" }, { value: "Damaged", label: "Damaged" }];
const condOptions = () => CONDITIONS.map((c) => ({ value: c.value, label: t(c.label) }));
export const STATUS_LABEL: Record<string, string> = {
  InStock: "In stock", InUse: "In use", InMaintenance: "In maintenance", PendingDisposal: "Pending disposal", Lost: "Lost", Stolen: "Stolen", WrittenOff: "Written off", Retired: "Retired", Disposed: "Disposed",
};

/** CUS-001 — hand an asset to a person. The list of people comes from a permission-gated search, so only those who may hand assets out can see it. */
export function CheckOutDrawer({ open, onClose, onDone, asset }: { open: boolean; onClose: () => void; onDone: () => void; asset: AssetDetail }) {
  const run = useRun(); const [q, setQ] = useState(""); const dq = useDebounced(q, 250);
  const [holderId, setHolderId] = useState(""); const [cond, setCond] = useState("Good"); const [due, setDue] = useState(""); const [note, setNote] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const people = useQuery(() => (open ? get<HolderOption[]>("/api/assets/holders", { q: dq.trim() || undefined }) : Promise.resolve([] as HolderOption[])), [open, dq]);
  useEffect(() => { if (open) { setQ(""); setHolderId(""); setCond("Good"); setDue(""); setNote(""); setErr({}); setForm(""); } }, [open]);

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    if (!holderId) { setErr({ holderUserId: t("Choose who receives it.") }); return; }
    setBusy(true);
    const r = await run(() => post(`/api/assets/${asset.id}/check-out`, { holderUserId: holderId, condition: cond, note: note.trim() || null, dueDate: due || null, version: asset.version }), t("Asset handed out."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    setErr({ holderUserId: r.fields?.holderUserId ?? "", dueDate: r.fields?.dueDate ?? "", condition: r.fields?.condition ?? "", note: r.fields?.note ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Check out")} description={`${asset.tag} · ${asset.name}`}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="checkout-form" disabled={busy}>{busy ? t("Saving…") : t("Hand out")}</Button></>}>
      <form id="checkout-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Find a person")} htmlFor="co-q"><TextInput id="co-q" data-autofocus value={q} placeholder={t("Name or email")} onChange={(e) => setQ(e.target.value)} /></Field>
        <Field label={t("Person")} htmlFor="co-holder" required error={err.holderUserId}>
          <SelectInput id="co-holder" value={holderId} invalid={!!err.holderUserId} placeholder={t("Choose a person…")}
            options={(people.data ?? []).map((p) => ({ value: p.id, label: `${p.name} · ${p.email}${p.department ? ` · ${p.department}` : ""}` }))} onChange={(e) => setHolderId(e.target.value)} />
        </Field>
        <div className="fgrid">
          <Field label={t("Condition")} htmlFor="co-cond" error={err.condition}><SelectInput id="co-cond" value={cond} options={condOptions()} onChange={(e) => setCond(e.target.value)} /></Field>
          <Field label={t("Return by")} htmlFor="co-due" error={err.dueDate}><TextInput id="co-due" type="date" value={due} onChange={(e) => setDue(e.target.value)} /></Field>
        </div>
        <Field label={t("Note")} htmlFor="co-note" error={err.note}><textarea id="co-note" rows={3} maxLength={500} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

/** CUS-003 — pass a held asset straight to another person, optionally to a new location or cost center. Each move gets its own handover receipt. */
export function TransferDrawer({ open, onClose, onDone, asset }: { open: boolean; onClose: () => void; onDone: () => void; asset: AssetDetail }) {
  const run = useRun(); const [q, setQ] = useState(""); const dq = useDebounced(q, 250);
  const [toId, setToId] = useState(""); const [cond, setCond] = useState("Good"); const [note, setNote] = useState(""); const [loc, setLoc] = useState(""); const [cc, setCc] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const people = useQuery(() => (open ? get<HolderOption[]>("/api/assets/holders", { q: dq.trim() || undefined }) : Promise.resolve([] as HolderOption[])), [open, dq]);
  // the location and cost center lists need master-data access; without it the choice is simply left out
  const locs = useQuery(() => (open ? get<AssetLocation[]>("/api/locations").catch(() => [] as AssetLocation[]) : Promise.resolve([] as AssetLocation[])), [open]);
  const ccs = useQuery(() => (open ? get<AssetCostCenter[]>("/api/cost-centers").catch(() => [] as AssetCostCenter[]) : Promise.resolve([] as AssetCostCenter[])), [open]);
  useEffect(() => { if (open) { setQ(""); setToId(""); setCond("Good"); setNote(""); setLoc(""); setCc(""); setErr({}); setForm(""); } }, [open]);

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    if (!toId) { setErr({ toUserId: t("Choose who receives it.") }); return; }
    setBusy(true);
    const r = await run(() => post(`/api/assets/${asset.id}/transfer`, { toUserId: toId, condition: cond, note: note.trim() || null, locationId: loc || null, costCenterId: cc || null, version: asset.version }), t("Asset transferred."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    setErr({ toUserId: r.fields?.toUserId ?? "", locationId: r.fields?.locationId ?? "", costCenterId: r.fields?.costCenterId ?? "", condition: r.fields?.condition ?? "", note: r.fields?.note ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Transfer")} description={`${asset.tag} · ${asset.name}${asset.holderName ? ` · ${t("now with {name}", { name: asset.holderName })}` : ""}`}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="transfer-form" disabled={busy}>{busy ? t("Saving…") : t("Transfer")}</Button></>}>
      <form id="transfer-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Find a person")} htmlFor="tr-q"><TextInput id="tr-q" data-autofocus value={q} placeholder={t("Name or email")} onChange={(e) => setQ(e.target.value)} /></Field>
        <Field label={t("New holder")} htmlFor="tr-to" required error={err.toUserId}>
          <SelectInput id="tr-to" value={toId} invalid={!!err.toUserId} placeholder={t("Choose a person…")}
            options={(people.data ?? []).filter((p) => p.id !== asset.holderUserId).map((p) => ({ value: p.id, label: `${p.name} · ${p.email}${p.department ? ` · ${p.department}` : ""}` }))} onChange={(e) => setToId(e.target.value)} />
        </Field>
        <div className="fgrid">
          <Field label={t("Condition now")} htmlFor="tr-cond" error={err.condition}><SelectInput id="tr-cond" value={cond} options={condOptions()} onChange={(e) => setCond(e.target.value)} /></Field>
          {(locs.data?.length ?? 0) > 0 && <Field label={t("New location")} htmlFor="tr-loc" error={err.locationId}><SelectInput id="tr-loc" value={loc} options={[{ value: "", label: t("Keep current") }, ...(locs.data ?? []).filter((l) => !l.archived).map((l) => ({ value: l.id, label: l.name }))]} onChange={(e) => setLoc(e.target.value)} /></Field>}
          {(ccs.data?.length ?? 0) > 0 && <Field label={t("New cost center")} htmlFor="tr-cc" error={err.costCenterId}><SelectInput id="tr-cc" value={cc} options={[{ value: "", label: t("Keep current") }, ...(ccs.data ?? []).filter((c) => !c.archived).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))]} onChange={(e) => setCc(e.target.value)} /></Field>}
        </div>
        <Field label={t("Note")} htmlFor="tr-note" error={err.note}><textarea id="tr-note" rows={3} maxLength={500} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

/** CUS-002 — take an asset back and record its condition. A damaged return sends it to maintenance. */
export function CheckInDrawer({ open, onClose, onDone, asset }: { open: boolean; onClose: () => void; onDone: () => void; asset: AssetDetail }) {
  const run = useRun(); const [cond, setCond] = useState("Good"); const [note, setNote] = useState(""); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setCond("Good"); setNote(""); setForm(""); } }, [open]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm(""); setBusy(true);
    const r = await run(() => post(`/api/assets/${asset.id}/check-in`, { condition: cond, note: note.trim() || null, version: asset.version }), t("Asset checked in."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); } else setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Check in")} description={`${asset.tag} · ${asset.name}${asset.holderName ? ` · ${asset.holderName}` : ""}`}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="checkin-form" disabled={busy}>{busy ? t("Saving…") : t("Take back")}</Button></>}>
      <form id="checkin-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Condition on return")} htmlFor="ci-cond"><SelectInput id="ci-cond" data-autofocus value={cond} options={condOptions()} onChange={(e) => setCond(e.target.value)} /></Field>
        {cond === "Damaged" && <p className="field-help">{t("A damaged asset goes to maintenance instead of back to stock.")}</p>}
        <Field label={t("Note")} htmlFor="ci-note"><textarea id="ci-note" rows={3} maxLength={500} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

/** Who has it now and who had it before (CUS-001/002 history). */
export function CustodyPanel({ asset, refreshKey }: { asset: AssetDetail; refreshKey: number }) {
  const q = useQuery(() => get<AssignmentItem[]>(`/api/assets/${asset.id}/assignments`), [asset.id, refreshKey]);
  const view = useListView(q.data, { pageSize: 10 });
  return (
    <Panel title={t("Custody")} description={asset.holderName ? t("With {name} right now.", { name: asset.holderName }) : t("Nobody holds this asset right now.")}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !q.data ? <SkeletonRows rows={3} /> : q.data.length === 0
        ? <EmptyState title={t("Never handed out")} description="" />
        : (
          <><table className="tbl" aria-label={t("Custody history")}>
            <thead><tr><th>{t("Person")}</th><th>{t("From")}</th><th>{t("To")}</th><th className="hide-sm">{t("Condition")}</th><th className="hide-sm">{t("Notes")}</th><th>{t("Receipt")}</th></tr></thead>
            <tbody>{view.pageRows.map((r) => (
              <tr key={r.id}>
                <td><b>{r.holderName}</b>{r.assignedByName && <small className="sub">{t("by {name}", { name: r.assignedByName })}</small>}{r.transferredFromName && <small className="sub">{t("transferred from {name}", { name: r.transferredFromName })}</small>}</td>
                <td>{fmtDateTime(r.assignedAt)}{r.dueDate && <small className="sub">{t("due {date}", { date: fmtDate(r.dueDate) })}</small>}</td>
                <td>{r.returnedAt ? fmtDateTime(r.returnedAt) : <Badge tone="green">{t("Now")}</Badge>}</td>
                <td className="hide-sm">{t(r.conditionOut)}{r.conditionIn ? ` → ${t(r.conditionIn)}` : ""}</td>
                <td className="hide-sm">{[r.noteOut, r.noteIn].filter(Boolean).join(" · ") || "—"}</td>
                <td>{r.receiptNo ? <Link href={`/assets/receipt/${r.id}`}>{r.receiptNo}</Link> : "—"}{r.acknowledgedAt && <small className="sub">{t("Confirmed {date}", { date: fmtDate(r.acknowledgedAt) })}</small>}</td>
              </tr>))}</tbody>
          </table><ListPager view={view} noun={t("hand-overs")} /></>)}
    </Panel>
  );
}

/** LCY-001…003 — move an asset to another status the lifecycle allows. The server decides what is offered; risky moves ask for a reason. */
export function StatusDrawer({ open, onClose, onDone, asset }: { open: boolean; onClose: () => void; onDone: () => void; asset: AssetDetail }) {
  const run = useRun(); const [to, setTo] = useState(""); const [reason, setReason] = useState(""); const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const opts = useQuery(() => (open ? get<{ status: string; needsReason: boolean }[]>(`/api/assets/${asset.id}/next-statuses`) : Promise.resolve([] as { status: string; needsReason: boolean }[])), [open, asset.id, asset.version]);
  useEffect(() => { if (open) { setTo(""); setReason(""); setErr({}); setForm(""); } }, [open]);
  const chosen = opts.data?.find((o) => o.status === to);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    if (!to) { setErr({ to: t("Choose a status.") }); return; }
    setBusy(true);
    const r = await run(() => post(`/api/assets/${asset.id}/status`, { to, reason: reason.trim() || null, version: asset.version }), t("Status updated."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    setErr({ to: r.fields?.to ?? "", reason: r.fields?.reason ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Change status")} description={`${asset.tag} · ${asset.name}`}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="status-form" disabled={busy || !opts.data?.length}>{busy ? t("Saving…") : t("Change status")}</Button></>}>
      <form id="status-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        {opts.data && opts.data.length === 0 && <p className="field-help">{t("No status changes are possible from here.")}</p>}
        <Field label={t("New status")} htmlFor="st-to" required error={err.to}>
          <SelectInput id="st-to" data-autofocus value={to} invalid={!!err.to} placeholder={t("Choose a status…")} options={(opts.data ?? []).map((o) => ({ value: o.status, label: t(STATUS_LABEL[o.status] ?? o.status) }))} onChange={(e) => setTo(e.target.value)} />
        </Field>
        <Field label={chosen?.needsReason ? t("Reason (required)") : t("Reason")} htmlFor="st-reason" required={chosen?.needsReason} error={err.reason}>
          <textarea id="st-reason" rows={3} maxLength={500} className="textarea" value={reason} onChange={(e) => setReason(e.target.value)} />
        </Field>
      </form>
    </Overlay>
  );
}
