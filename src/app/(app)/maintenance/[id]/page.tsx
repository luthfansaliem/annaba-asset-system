"use client";

import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { ArrowLeft, CheckCircle2, CirclePlay, DollarSign, UserCog, XCircle } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Checkbox, Field, SelectInput, TextInput } from "@/components/ui/field";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { ActionDrawer, PriorityBadge, WoStatusBadge } from "@/components/assets/maintenance-ui";
import { Require } from "@/components/page-guard";
import { get, post, put } from "@/lib/api/client";
import type { ChecklistStep, HolderOption, WorkOrderDetail } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${n}`; } };
function Pairs({ rows }: { rows: [string, React.ReactNode][] }) {
  return <div className="kv wide">{rows.map(([k, v]) => <span key={k} style={{ display: "contents" }}><span>{k}</span><b>{v ?? "—"}</b></span>)}</div>;
}
type Dlg = null | "complete" | "cost" | "cancel" | "assign";

function Detail() {
  const { id } = useParams<{ id: string }>(); const { can, user } = useAuth(); const run = useRun();
  const q = useQuery(() => get<WorkOrderDetail>(`/api/work-orders/${id}`), [id]);
  const [dlg, setDlg] = useState<Dlg>(null); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  const [local, setLocal] = useState<ChecklistStep[] | null>(null); // ticks show at once; the server answer replaces them
  // Ticks are sent one step at a time and strictly in order, so quick ticks never overtake (and undo) each other.
  const ticks = useRef<{ chain: Promise<void>; pending: number; failed: boolean }>({ chain: Promise.resolve(), pending: 0, failed: false });
  // A reload that lands while a tick is still saving (a slow server) holds the order as it was before that tick: keep the ticks on screen until the queue is empty.
  useEffect(() => { if (ticks.current.pending === 0) setLocal(null); }, [q.data]);
  const [resolution, setResolution] = useState(""); const [reason, setReason] = useState(""); const [who, setWho] = useState("");
  const [cost, setCost] = useState({ kind: "Parts", description: "", amount: "", hours: "" });
  const people = useQuery(() => (dlg === "assign" ? get<HolderOption[]>("/api/work-orders/assignees") : Promise.resolve([] as HolderOption[])), [dlg]);

  if (q.error) return <ErrorState message={q.error.message} onRetry={q.reload} />;
  if (!q.data) return <SkeletonRows rows={6} />;
  const w = q.data; const manage = can("maintenance.manage"); const mineOrManager = can("maintenance.execute") && (manage || w.assignedTo === user?.id);
  const running = w.status === "InProgress"; const ended = w.status === "Closed" || w.status === "Cancelled";
  const open = (d: Dlg) => { setDlg(d); setErr(""); setResolution(""); setReason(""); setWho(w.assignedTo ?? ""); setCost({ kind: "Parts", description: "", amount: "", hours: "" }); };

  async function act(fn: () => Promise<unknown>, ok: string) {
    setBusy(true); setErr("");
    await ticks.current.chain; // finish saving ticks before completing
    const r = await run(fn, ok, { silent: true });
    setBusy(false);
    if (r.ok) { setDlg(null); q.reload(); } else setErr([r.error, r.fields?.resolution, r.fields?.reason, r.fields?.amount, r.fields?.description, r.fields?.assignedTo].filter(Boolean).join(" "));
  }
  const toggle = (i: number, done: boolean) => {
    setLocal((prev) => (prev ?? w.checklist).map((s, j) => (j === i ? { ...s, done } : s)));
    const tk = ticks.current; tk.pending++;
    tk.chain = tk.chain.then(async () => {
      if (!(await run(() => put(`/api/work-orders/${id}/checklist`, { index: i, done }))).ok) tk.failed = true;
      if (--tk.pending === 0) { if (tk.failed) setLocal(null); tk.failed = false; q.reload(); } // show the saved state once the queue is empty
    });
  };
  const simple = (path: string, ok: string, title: string, label: string, body: string) => setConfirm({ title, confirmLabel: label, body: <>{body}</>, onConfirm: async () => { if ((await run(() => post(`/api/work-orders/${id}/${path}`), ok)).ok) q.reload(); } });

  return (
    <Require perm="maintenance.read">
      <p><Link href="/maintenance" className="link-btn"><ArrowLeft size={14} /> {t("Back to work orders")}</Link></p>
      <PageHeader title={`${w.number} · ${w.title}`} description={`${w.assetTag} · ${w.assetName}`}
        actions={<div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
          <WoStatusBadge s={w.status} overdue={w.overdue} />
          {mineOrManager && (w.status === "Open" || w.status === "Assigned") && <Button variant="primary" onClick={() => simple("start", t("Work started."), t("Start this work?"), t("Start"), t("A shelved asset goes into maintenance while it is worked on."))}><CirclePlay size={15} /> {t("Start")}</Button>}
          {mineOrManager && running && <Button variant="primary" onClick={() => open("complete")}><CheckCircle2 size={15} /> {t("Complete")}</Button>}
          {mineOrManager && !ended && w.status !== "Completed" && <Button onClick={() => open("cost")}><DollarSign size={15} /> {t("Add cost")}</Button>}
          {manage && (w.status === "Open" || w.status === "Assigned") && <Button onClick={() => open("assign")}><UserCog size={15} /> {t("Assign")}</Button>}
          {manage && w.status === "Completed" && <Button variant="primary" onClick={() => simple("close", t("Work order closed."), t("Close this work order?"), t("Close"), t("Nothing more can be added after this."))}>{t("Close")}</Button>}
          {manage && !ended && w.status !== "Completed" && <Button variant="danger-outline" onClick={() => open("cancel")}><XCircle size={15} /> {t("Cancel work")}</Button>}
        </div>} />
      <div className="stack">
        <Panel title={t("Details")}>
          <Pairs rows={[
            [t("Asset"), <Link key="a" href={`/assets/${w.assetId}`}>{w.assetTag} · {w.assetName}</Link>], [t("Asset status"), w.assetStatus], [t("Type"), t(w.kind)], [t("Priority"), <PriorityBadge key="p" p={w.priority} />],
            [t("Due"), w.dueDate ? fmtDate(w.dueDate) : "—"], [t("Assigned to"), w.assignedToName], [t("Raised by"), w.requestedByName ?? t("Schedule")], [t("Created"), fmtDateTime(w.createdAt)],
            [t("Started"), w.startedAt ? fmtDateTime(w.startedAt) : "—"], [t("Completed"), w.completedAt ? fmtDateTime(w.completedAt) : "—"],
          ]} />
          {w.description && <p style={{ marginTop: 12 }}>{w.description}</p>}
          {w.resolution && <p style={{ marginTop: 12 }}><b>{t("Outcome")}:</b> {w.resolution}</p>}
        </Panel>
        {w.checklist.length > 0 && (
          <Panel title={t("Checklist")} description={running ? t("Tick every step before completing.") : undefined}>
            <ul style={{ listStyle: "none", padding: 0, margin: 0, display: "grid", gap: 8 }}>
              {(local ?? w.checklist).map((s, i) => (
                <li key={i}><label className="row" style={{ gap: 8 }}><Checkbox checked={s.done} disabled={!(running && mineOrManager)} onChange={(e) => toggle(i, e.target.checked)} aria-label={s.text} /> <span style={s.done ? { textDecoration: "line-through" } : undefined}>{s.text}</span></label></li>
              ))}
            </ul>
          </Panel>
        )}
        <Panel title={t("Costs")} description={w.totalHours ? t("{n} hours recorded", { n: w.totalHours }) : undefined}>
          {w.costs.length === 0 ? <p className="field-help">{t("Nothing recorded yet.")}</p> : (
            <table className="tbl" aria-label={t("Costs")}>
              <thead><tr><th>{t("Type")}</th><th>{t("What")}</th><th className="hide-sm">{t("Hours")}</th>{w.costs.some((c) => c.amount !== undefined) && <th>{t("Amount")}</th>}<th className="hide-md">{t("By")}</th></tr></thead>
              <tbody>{w.costs.map((c) => <tr key={c.id}><td>{t(c.kind)}</td><td>{c.description}</td><td className="hide-sm">{c.hours ?? "—"}</td>{c.amount !== undefined && <td>{money(c.amount, c.currency)}</td>}<td className="hide-md">{c.byName ?? "—"}</td></tr>)}</tbody>
              {w.costTotals && w.costTotals.length > 0 && <tfoot><tr><th colSpan={3}>{t("Total")}</th><th colSpan={2}>{w.costTotals.map((c) => money(c.total, c.currency)).join(" · ")}</th></tr></tfoot>}
            </table>
          )}
        </Panel>
      </div>

      <ActionDrawer open={dlg === "complete"} onClose={() => setDlg(null)} title={t("Complete work")} submitLabel={t("Complete")} busy={busy} error={err}
        onSubmit={() => void act(() => post(`/api/work-orders/${id}/complete`, { resolution }), t("Work completed."))}>
        <Field label={t("What was done?")} htmlFor="wc-res" required><textarea id="wc-res" data-autofocus rows={4} maxLength={2000} className="textarea" value={resolution} onChange={(e) => setResolution(e.target.value)} /></Field>
      </ActionDrawer>
      <ActionDrawer open={dlg === "cancel"} onClose={() => setDlg(null)} title={t("Cancel work")} submitLabel={t("Cancel work")} busy={busy} error={err}
        onSubmit={() => void act(() => post(`/api/work-orders/${id}/cancel`, { reason }), t("Work cancelled."))}>
        <Field label={t("Why (required)")} htmlFor="wx-reason" required><textarea id="wx-reason" data-autofocus rows={3} maxLength={500} className="textarea" value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
      </ActionDrawer>
      <ActionDrawer open={dlg === "assign"} onClose={() => setDlg(null)} title={t("Assign work")} submitLabel={t("Save")} busy={busy} error={err}
        onSubmit={() => void act(() => post(`/api/work-orders/${id}/assign`, { assignedTo: who || null }), t("Assignment saved."))}>
        <Field label={t("Assign to")} htmlFor="wa-who"><SelectInput id="wa-who" data-autofocus value={who} options={[{ value: "", label: t("— Not assigned —") }, ...(people.data ?? []).map((p) => ({ value: p.id, label: `${p.name} · ${p.email}` }))]} onChange={(e) => setWho(e.target.value)} /></Field>
      </ActionDrawer>
      <ActionDrawer open={dlg === "cost"} onClose={() => setDlg(null)} title={t("Add cost")} submitLabel={t("Add")} busy={busy} error={err}
        onSubmit={() => void act(() => post(`/api/work-orders/${id}/costs`, { kind: cost.kind, description: cost.description, amount: cost.amount === "" ? null : Number(cost.amount), hours: cost.hours === "" ? null : Number(cost.hours) }), t("Cost added."))}>
        <div className="fgrid">
          <Field label={t("Type")} htmlFor="ac-kind"><SelectInput id="ac-kind" data-autofocus value={cost.kind} options={["Parts", "Labor", "Vendor", "Other"].map((k) => ({ value: k, label: t(k) }))} onChange={(e) => setCost({ ...cost, kind: e.target.value })} /></Field>
          <Field label={t("Amount (IDR)")} htmlFor="ac-amount" required><TextInput id="ac-amount" inputMode="decimal" value={cost.amount} onChange={(e) => setCost({ ...cost, amount: e.target.value })} /></Field>
        </div>
        <Field label={t("What")} htmlFor="ac-desc" required><TextInput id="ac-desc" value={cost.description} onChange={(e) => setCost({ ...cost, description: e.target.value })} /></Field>
        <Field label={t("Hours (optional)")} htmlFor="ac-hours"><TextInput id="ac-hours" inputMode="decimal" value={cost.hours} onChange={(e) => setCost({ ...cost, hours: e.target.value })} /></Field>
      </ActionDrawer>
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Require>
  );
}
export default function WorkOrderPage() { return <Detail />; }
