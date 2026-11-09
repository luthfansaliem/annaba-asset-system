"use client";

import { useListView } from "@/lib/list-view";
import { ListBar, ListPager } from "@/components/data/list-view";
import { useEffect, useState } from "react";
import { Copy, KeyRound, Plus, Webhook } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Overlay } from "@/components/ui/overlay";
import { Checkbox, Field, TextInput } from "@/components/ui/field";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { Require } from "@/components/page-guard";
import { del, get, post, put } from "@/lib/api/client";
import type { ApiKeyRow, DeliveryRow, IntegrationCatalog, WebhookRow } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { useToast } from "@/lib/toast";
import { t } from "@/i18n";

/** A value that is shown exactly once (a new API key or webhook secret). */
function OnceDialog({ title, label, value, onClose }: { title: string; label: string; value: string | null; onClose: () => void }) {
  const { notify } = useToast();
  return (
    <Overlay open={!!value} onClose={onClose} title={title} description={t("Copy it now. It is not shown again. If you lose it, make a new one.")}
      footer={<Button variant="primary" onClick={onClose}>{t("I have copied it")}</Button>}>
      <div className="stack">
        <label className="fl"><span style={{ fontWeight: 700, fontSize: 12 }}>{label}</span>
          <div className="ctl" style={{ marginTop: 5 }}><input readOnly aria-label={label} value={value ?? ""} onFocus={(e) => e.currentTarget.select()} style={{ fontFamily: "monospace" }} /></div></label>
        <Button onClick={() => { void navigator.clipboard?.writeText(value ?? "").then(() => notify("success", t("Copied."))); }}><Copy size={14} /> {t("Copy")}</Button>
      </div>
    </Overlay>
  );
}

// ───────── API keys ─────────
function KeyDrawer({ open, onClose, onMade, catalog }: { open: boolean; onClose: () => void; onMade: (token: string) => void; catalog: IntegrationCatalog | undefined }) {
  const run = useRun(); const [name, setName] = useState(""); const [scopes, setScopes] = useState<string[]>(["assets:read"]); const [days, setDays] = useState("365");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setName(""); setScopes(["assets:read"]); setDays("365"); setErr({}); setForm(""); } }, [open]);
  const SCOPE_TEXT: Record<string, string> = { "assets:read": t("Read assets, categories and locations"), "costs:read": t("Also see what assets cost"), "finance:read": t("Read depreciation figures (needs the costs scope)") };
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (name.trim().length < 3) n.name = t("Use at least 3 characters.");
    if (scopes.length === 0) n.scopes = t("Choose at least one.");
    if (days.trim() !== "" && !(Number.isInteger(Number(days)) && Number(days) >= 1 && Number(days) <= 730)) n.expiresInDays = t("Use 1–730 days, or leave empty for no expiry.");
    setErr(n); if (Object.keys(n).length) return;
    setBusy(true);
    const r = await run(() => post<{ token: string }>("/api/api-keys", { name: name.trim(), scopes, expiresInDays: days.trim() === "" ? null : Number(days) }), undefined, { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onMade(r.data.token); return; }
    setErr({ name: r.fields?.name ?? "", scopes: r.fields?.scopes ?? "", expiresInDays: r.fields?.expiresInDays ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("New API key")} description={t("A read-only key for another system. It can never change anything.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="key-form" disabled={busy}>{busy ? t("Creating…") : t("Create key")}</Button></>}>
      <form id="key-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Name")} htmlFor="ak-name" required error={err.name}><TextInput id="ak-name" data-autofocus value={name} placeholder={t("e.g. BI dashboard")} invalid={!!err.name} onChange={(e) => setName(e.target.value)} /></Field>
        <fieldset className="fl"><legend style={{ fontWeight: 700, fontSize: 12 }}>{t("What it may read")}</legend>
          {(catalog?.scopes ?? []).map((s) => <label key={s} className="row" style={{ gap: 8, margin: "6px 0" }}><Checkbox checked={scopes.includes(s)} onChange={(e) => setScopes((p) => (e.target.checked ? [...p, s] : p.filter((x) => x !== s)))} /> <span><code>{s}</code> · {SCOPE_TEXT[s] ?? s}</span></label>)}
          {err.scopes && <p className="field-error" role="alert">{err.scopes}</p>}
        </fieldset>
        <Field label={t("Valid for (days)")} htmlFor="ak-days" error={err.expiresInDays}><TextInput id="ak-days" inputMode="numeric" value={days} placeholder={t("Empty = never expires")} invalid={!!err.expiresInDays} onChange={(e) => setDays(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

function KeysPanel({ catalog }: { catalog: IntegrationCatalog | undefined }) {
  const run = useRun(); const q = useQuery(() => get<ApiKeyRow[]>("/api/api-keys"), []);
  const view = useListView(q.data, { pageSize: 10 });
  const [open, setOpen] = useState(false); const [token, setToken] = useState<string | null>(null); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const revoke = (k: ApiKeyRow) => setConfirm({
    title: t("Revoke {name}?", { name: k.name }), danger: true, confirmLabel: t("Revoke"), body: <>{t("Anything using this key stops working at once. This can't be undone.")}</>,
    onConfirm: async () => { if ((await run(() => post(`/api/api-keys/${k.id}/revoke`), t("Key revoked."))).ok) q.reload(); },
  });
  return (
    <Panel title={t("API keys")} description={t("Let another system read your asset data. Calls go to /api/integration/v1 with an Authorization: Bearer header.")}
      actions={<Button size="sm" variant="primary" onClick={() => setOpen(true)}><Plus size={14} /> {t("New API key")}</Button>}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !q.data ? <SkeletonRows rows={2} /> : q.data.length === 0 ? <p className="muted">{t("No API keys yet.")}</p> : (
        <><table className="tbl" aria-label={t("API keys")}>
          <thead><tr><th>{t("Name")}</th><th>{t("Key")}</th><th className="hide-sm">{t("Scopes")}</th><th className="hide-md">{t("Last used")}</th><th>{t("Status")}</th><th /></tr></thead>
          <tbody>{view.pageRows.map((k) => (
            <tr key={k.id}>
              <td><b>{k.name}</b><small className="sub">{k.createdByName ?? "—"} · {fmtDateTime(k.createdAt)}</small></td>
              <td><code>{k.prefix}…</code></td><td className="hide-sm">{k.scopes.join(", ")}</td><td className="hide-md">{k.lastUsedAt ? fmtDateTime(k.lastUsedAt) : t("Never")}</td>
              <td>{k.revokedAt ? <Badge tone="gray">{t("Revoked")}</Badge> : !k.active ? <Badge tone="orange">{t("Expired")}</Badge> : <Badge tone="green">{t("Active")}</Badge>}{k.expiresAt && k.active && <small className="sub">{t("expires {date}", { date: fmtDateTime(k.expiresAt) })}</small>}</td>
              <td>{k.active && <Button size="sm" variant="danger-outline" aria-label={t("Revoke {name}", { name: k.name })} onClick={() => revoke(k)}>{t("Revoke")}</Button>}</td>
            </tr>))}</tbody>
        </table><ListPager view={view} noun={t("keys")} /></>)}
      <KeyDrawer open={open} onClose={() => setOpen(false)} catalog={catalog} onMade={(tk) => { setToken(tk); q.reload(); }} />
      <OnceDialog title={t("Your new API key")} label={t("API key")} value={token} onClose={() => setToken(null)} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Panel>
  );
}

// ───────── webhooks ─────────
function HookDrawer({ open, item, onClose, onDone, onSecret, catalog }: { open: boolean; item: WebhookRow | null; onClose: () => void; onDone: () => void; onSecret: (s: string) => void; catalog: IntegrationCatalog | undefined }) {
  const run = useRun(); const [name, setName] = useState(""); const [url, setUrl] = useState(""); const [all, setAll] = useState(true); const [events, setEvents] = useState<string[]>([]);
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!open) return;
    setName(item?.name ?? ""); setUrl(item?.url ?? ""); setAll(!item || item.events.includes("*")); setEvents(item && !item.events.includes("*") ? item.events : []); setErr({}); setForm("");
  }, [open, item]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (name.trim().length < 3) n.name = t("Use at least 3 characters.");
    if (!/^https?:\/\//i.test(url.trim())) n.url = t("The address must start with https://.");
    if (!all && events.length === 0) n.events = t("Choose at least one event, or all.");
    setErr(n); if (Object.keys(n).length) return;
    const body = { name: name.trim(), url: url.trim(), events: all ? ["*"] : events, version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put<{ secret?: string }>(`/api/webhooks/${item.id}`, body) : post<{ secret?: string }>("/api/webhooks", body)), item ? t("Webhook saved.") : undefined, { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); if (!item && r.data.secret) onSecret(r.data.secret); return; }
    setErr({ name: r.fields?.name ?? "", url: r.fields?.url ?? "", events: r.fields?.events ?? "" }); setForm(r.error);
  }
  const names = (catalog?.events ?? []).filter((x) => x !== "ping");
  return (
    <Overlay open={open} onClose={onClose} side="right" title={item ? t("Edit webhook") : t("New webhook")} description={t("We send each event to this address, signed so you can check it is really from us.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="hook-form" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></>}>
      <form id="hook-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <Field label={t("Name")} htmlFor="wh-name" required error={err.name}><TextInput id="wh-name" data-autofocus value={name} invalid={!!err.name} onChange={(e) => setName(e.target.value)} /></Field>
        <Field label={t("Address")} htmlFor="wh-url" required error={err.url} hint={t("A public https address. Private and internal addresses are refused.")}><TextInput id="wh-url" value={url} placeholder="https://example.com/hooks/assets" invalid={!!err.url} onChange={(e) => setUrl(e.target.value)} /></Field>
        <fieldset className="fl"><legend style={{ fontWeight: 700, fontSize: 12 }}>{t("Events")}</legend>
          <label className="row" style={{ gap: 8, margin: "6px 0" }}><Checkbox checked={all} onChange={(e) => setAll(e.target.checked)} /> {t("All events")}</label>
          {!all && names.map((x) => <label key={x} className="row" style={{ gap: 8, margin: "4px 0" }}><Checkbox checked={events.includes(x)} onChange={(e) => setEvents((p) => (e.target.checked ? [...p, x] : p.filter((y) => y !== x)))} /> <code>{x}</code></label>)}
          {err.events && <p className="field-error" role="alert">{err.events}</p>}
        </fieldset>
      </form>
    </Overlay>
  );
}

function DeliveriesDrawer({ hook, onClose }: { hook: WebhookRow | null; onClose: () => void }) {
  const q = useQuery(() => (hook ? get<DeliveryRow[]>(`/api/webhooks/${hook.id}/deliveries`) : Promise.resolve([] as DeliveryRow[])), [hook?.id]);
  const view = useListView(q.data, { pageSize: 10 });
  return (
    <Overlay open={!!hook} onClose={onClose} side="right" title={t("Recent deliveries")} description={hook?.name}
      footer={<Button onClick={onClose}>{t("Close")}</Button>}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !q.data ? <SkeletonRows rows={3} /> : q.data.length === 0 ? <p className="muted">{t("Nothing sent yet.")}</p> : (
        <><table className="tbl" aria-label={t("Recent deliveries")}>
          <thead><tr><th>{t("Event")}</th><th>{t("Status")}</th><th>{t("Tries")}</th></tr></thead>
          <tbody>{view.pageRows.map((d) => <tr key={d.id}><td><code>{d.eventType}</code><small className="sub">{fmtDateTime(d.createdAt)}</small></td>
            <td><Badge tone={d.status === "Delivered" ? "green" : d.status === "Failed" ? "red" : "orange"}>{t(d.status)}</Badge>{d.lastError && <small className="sub">{d.lastError}{d.lastStatus ? ` (${d.lastStatus})` : ""}</small>}</td><td>{d.attempts}</td></tr>)}</tbody>
        </table><ListPager view={view} noun={t("deliveries")} /></>)}
    </Overlay>
  );
}

function HooksPanel({ catalog }: { catalog: IntegrationCatalog | undefined }) {
  const run = useRun(); const q = useQuery(() => get<WebhookRow[]>("/api/webhooks"), []);
  const view = useListView(q.data, { pageSize: 10 });
  const [edit, setEdit] = useState<WebhookRow | null>(null); const [open, setOpen] = useState(false); const [secret, setSecret] = useState<string | null>(null);
  const [log, setLog] = useState<WebhookRow | null>(null); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const rotate = (w: WebhookRow) => setConfirm({
    title: t("Make a new secret for {name}?", { name: w.name }), confirmLabel: t("Make new secret"), body: <>{t("The old secret stops working at once, so update the receiver straight away.")}</>,
    onConfirm: async () => { const r = await run(() => post<{ secret: string }>(`/api/webhooks/${w.id}/rotate-secret`), undefined); if (r.ok) { setSecret(r.data.secret); q.reload(); } },
  });
  const remove = (w: WebhookRow) => setConfirm({
    title: t("Remove {name}?", { name: w.name }), danger: true, confirmLabel: t("Remove"), body: <>{t("Events stop being sent and its history is deleted.")}</>,
    onConfirm: async () => { if ((await run(() => del(`/api/webhooks/${w.id}`), t("Webhook removed."))).ok) q.reload(); },
  });
  const toggle = async (w: WebhookRow) => { if ((await run(() => put(`/api/webhooks/${w.id}`, { name: w.name, url: w.url, events: w.events, active: !w.active, version: w.version }), w.active ? t("Webhook paused.") : t("Webhook switched on."))).ok) q.reload(); };
  const test = async (w: WebhookRow) => { await run(() => post(`/api/webhooks/${w.id}/test`), t("Test event queued. It is sent in a few seconds.")); };
  return (
    <Panel title={t("Webhooks")} description={t("Send events to another system when assets change. Each request carries an X-Annaba-Signature header.")}
      actions={<Button size="sm" variant="primary" onClick={() => { setEdit(null); setOpen(true); }}><Plus size={14} /> {t("New webhook")}</Button>}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !q.data ? <SkeletonRows rows={2} /> : q.data.length === 0 ? <p className="muted">{t("No webhooks yet.")}</p> : (
        <><table className="tbl" aria-label={t("Webhooks")}>
          <thead><tr><th>{t("Name")}</th><th className="hide-sm">{t("Events")}</th><th>{t("Status")}</th><th /></tr></thead>
          <tbody>{view.pageRows.map((w) => (
            <tr key={w.id}>
              <td><b>{w.name}</b><small className="sub">{w.url}</small></td>
              <td className="hide-sm">{w.events.includes("*") ? t("All events") : w.events.length}</td>
              <td>{w.active ? <Badge tone="green">{t("Active")}</Badge> : <Badge tone="orange">{t("Off")}</Badge>}{w.disabledReason && <small className="sub">{w.disabledReason}</small>}{w.pending > 0 && <small className="sub">{t("{n} waiting", { n: w.pending })}</small>}</td>
              <td><span className="row" style={{ gap: 6, flexWrap: "wrap" }}>
                <Button size="sm" onClick={() => void test(w)}>{t("Send test")}</Button>
                <Button size="sm" onClick={() => setLog(w)}>{t("Deliveries")}</Button>
                <Button size="sm" onClick={() => { setEdit(w); setOpen(true); }}>{t("Edit")}</Button>
                <Button size="sm" onClick={() => void toggle(w)}>{w.active ? t("Pause") : t("Switch on")}</Button>
                <Button size="sm" onClick={() => rotate(w)}>{t("New secret")}</Button>
                <Button size="sm" variant="danger-outline" aria-label={t("Remove {name}", { name: w.name })} onClick={() => remove(w)}>{t("Remove")}</Button>
              </span></td>
            </tr>))}</tbody>
        </table><ListPager view={view} noun={t("webhooks")} /></>)}
      <HookDrawer open={open} item={edit} catalog={catalog} onClose={() => setOpen(false)} onDone={q.reload} onSecret={setSecret} />
      <DeliveriesDrawer hook={log} onClose={() => setLog(null)} />
      <OnceDialog title={t("Signing secret")} label={t("Signing secret")} value={secret} onClose={() => setSecret(null)} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Panel>
  );
}

export default function IntegrationsPage() {
  const catalog = useQuery(() => get<IntegrationCatalog>("/api/api-keys/catalog"), []);
  return (
    <Require perm="integrations.manage">
      <PageHeader title={t("Integrations")} description={t("Connect other systems: let them read your assets, or tell them when something changes.")} />
      <div className="stack">
        <KeysPanel catalog={catalog.data} />
        <HooksPanel catalog={catalog.data} />
      </div>
      <p className="field-help" style={{ marginTop: 10 }}><KeyRound size={13} /> <Webhook size={13} /> {t("Costs are never included in webhook events. Keys and secrets are shown once.")}</p>
    </Require>
  );
}
