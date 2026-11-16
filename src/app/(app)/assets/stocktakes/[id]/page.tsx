"use client";

import { KpiRow } from "@/components/charts/analytics";
import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { ArrowLeft, Download, ScanLine } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { BulkReadPanel } from "@/components/assets/rfid";
import { Card, Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Tabs } from "@/components/ui/tabs";
import { Overlay } from "@/components/ui/overlay";
import { Checkbox, Field, SelectInput, TextInput } from "@/components/ui/field";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { DataTable, type Column } from "@/components/data/data-table";
import { Pagination } from "@/components/data/pagination";
import { EmptyState } from "@/components/data/empty-state";
import { QrScanner } from "@/components/assets/qr-scanner";
import { Require } from "@/components/page-guard";
import { get, messageOf, post } from "@/lib/api/client";
import { isNetworkFailure, loadQueue, newScan, replay, saveQueue, type QueuedScan, type QueueState } from "@/lib/offline-queue";
import type { AssetLocation, Paged, StocktakeItemRow, StocktakeSummary } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useDebounced, useQuery } from "@/lib/hooks";
import { fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

type Filter = "unresolved" | "pending" | "found" | "missing" | "elsewhere" | "damaged" | "unexpected" | "all";
const RESULT: Record<StocktakeItemRow["result"], [BadgeTone, string]> = { Pending: ["gray", "Not counted"], Found: ["green", "Found"], Missing: ["red", "Missing"], FoundElsewhere: ["orange", "Found elsewhere"], Damaged: ["orange", "Damaged"] };
const RESOLUTION: Record<StocktakeItemRow["resolution"], string> = { None: "", Corrected: "Location corrected", MarkedLost: "Marked lost", Maintenance: "Sent to maintenance", Explained: "Explained" };

function Tile({ label, value, tone, hint }: { label: string; value: React.ReactNode; tone?: string; hint?: string }) {
  return <Card className="stat"><div><small>{label}</small><div className="v" style={tone ? { color: tone } : undefined}>{value}</div>{hint && <div className="lbl">{hint}</div>}</div></Card>;
}

function ResolveDrawer({ stocktakeId, item, onClose, onDone }: { stocktakeId: string; item: StocktakeItemRow | null; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [res, setRes] = useState(""); const [note, setNote] = useState(""); const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const [seed, setSeed] = useState<string | null>(null);
  if ((item?.id ?? null) !== seed) { setSeed(item?.id ?? null); setRes(""); setNote(""); setErr({}); setForm(""); }
  const options: { value: string; label: string }[] = [];
  if (item) {
    if (item.result === "FoundElsewhere" || (item.unexpected && item.foundLocation)) options.push({ value: "Corrected", label: t("Correct the location in the register") });
    if (item.result === "Missing") options.push({ value: "MarkedLost", label: t("Mark it as lost") });
    if (item.result === "Damaged") options.push({ value: "Maintenance", label: t("Send it to maintenance") });
    options.push({ value: "Explained", label: t("Leave as is, with an explanation") });
  }
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    if (!item) return;
    if (!res) { setErr({ resolution: t("Choose how to resolve it.") }); return; }
    setBusy(true);
    const r = await run(() => post(`/api/stocktakes/${stocktakeId}/items/${item.id}/resolve`, { resolution: res, note: note.trim() || null }), t("Difference resolved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); return; }
    setErr({ resolution: r.fields?.resolution ?? "", note: r.fields?.note ?? "" }); setForm(r.error);
  }
  return (
    <Overlay open={!!item} onClose={onClose} side="right" title={t("Resolve difference")} description={item ? `${item.tag} · ${item.name}` : undefined}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="resolve-form" disabled={busy}>{busy ? t("Saving…") : t("Resolve")}</Button></>}>
      <form id="resolve-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        {item && <p className="field-help">{t(RESULT[item.result][1])}{item.expectedLocation ? ` · ${t("expected in {place}", { place: item.expectedLocation })}` : ""}{item.foundLocation ? ` · ${t("found in {place}", { place: item.foundLocation })}` : ""}{item.note ? ` · ${item.note}` : ""}</p>}
        <Field label={t("How do you resolve it?")} htmlFor="rs-res" required error={err.resolution}>
          <SelectInput id="rs-res" data-autofocus value={res} invalid={!!err.resolution} placeholder={t("Choose…")} options={options} onChange={(e) => setRes(e.target.value)} />
        </Field>
        <Field label={res === "MarkedLost" || res === "Explained" ? t("Why (required)") : t("Note")} htmlFor="rs-note" required={res === "MarkedLost" || res === "Explained"} error={err.note}>
          <textarea id="rs-note" rows={3} maxLength={500} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} />
        </Field>
      </form>
    </Overlay>
  );
}

function Detail() {
  const { id } = useParams<{ id: string }>(); const { can, user } = useAuth(); const run = useRun(); const uid = user?.id ?? "";
  const [queue, setQueue] = useState<QueueState>({ waiting: [], refused: [] }); const [online, setOnline] = useState(true); const [syncing, setSyncing] = useState(false); const busyRef = useRef(false);
  const [filter, setFilter] = useState<Filter>("unresolved"); const [q, setQ] = useState(""); const dq = useDebounced(q, 250); const [page, setPage] = useState(1); const [k, setK] = useState(0);
  const [tag, setTag] = useState(""); const [where, setWhere] = useState(""); const [damaged, setDamaged] = useState(false); const [note, setNote] = useState("");
  const [last, setLast] = useState<{ ok: boolean; text: string } | null>(null); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null); const [resolve, setResolve] = useState<StocktakeItemRow | null>(null);

  const s = useQuery(() => get<StocktakeSummary>(`/api/stocktakes/${id}`), [id, k]);
  const locs = useQuery(() => (can("asset_master.read") ? get<AssetLocation[]>("/api/locations") : Promise.resolve([] as AssetLocation[])), []);
  const items = useQuery(() => get<Paged<StocktakeItemRow>>(`/api/stocktakes/${id}/items`, { filter, q: dq.trim() || undefined, page, pageSize: 25 }), [id, filter, dq, page, k]);
  const bump = () => setK((n) => n + 1);

  // ── offline scanning: what could not be sent is kept on this device and replayed in order ──
  const keep = useCallback((next: QueueState) => { setQueue(next); if (uid) saveQueue(uid, id, next); }, [uid, id]);
  useEffect(() => { if (uid) setQueue(loadQueue(uid, id)); }, [uid, id]);
  useEffect(() => {
    const up = () => setOnline(true), down = () => setOnline(false);
    setOnline(navigator.onLine); window.addEventListener("online", up); window.addEventListener("offline", down);
    return () => { window.removeEventListener("online", up); window.removeEventListener("offline", down); };
  }, []);
  const queueRef = useRef(queue); queueRef.current = queue;
  const sync = useCallback(async () => {
    if (busyRef.current || queueRef.current.waiting.length === 0) return;
    busyRef.current = true; setSyncing(true);
    try {
      const r = await replay(queueRef.current, async (sc) => { await post(`/api/stocktakes/${id}/count`, { tag: sc.tag, result: sc.result, locationId: sc.locationId, note: sc.note, countedAt: sc.at }, { noReauth: true }); }, keep);
      keep(r.state); if (r.sent > 0) bump();
    } finally { busyRef.current = false; setSyncing(false); }
  }, [id, keep]);
  useEffect(() => { if (online && queue.waiting.length > 0) void sync(); }, [online, queue.waiting.length, sync]);
  useEffect(() => { if (queue.waiting.length === 0) return; const h = setInterval(() => void sync(), 15_000); return () => clearInterval(h); }, [queue.waiting.length, sync]);

  if (s.error) return <ErrorState message={s.error.message} onRetry={s.reload} />;
  if (!s.data) return <SkeletonRows rows={6} />;
  const x = s.data; const open = x.status === "Open";
  const rows = items.data?.data ?? []; const total = items.data?.total ?? 0; const pageCount = Math.max(1, Math.ceil(total / 25));

  async function scan(value: string) {
    const v = value.trim(); if (!v) return;
    const input = { tag: v, result: (damaged ? "Damaged" : "Found") as QueuedScan["result"], locationId: where || null, note: note.trim() || null };
    if (damaged && !input.note) { setLast({ ok: false, text: t("Say what is wrong with it.") }); return; }
    const saveForLater = () => {
      keep({ ...queueRef.current, waiting: [...queueRef.current.waiting, newScan(input)] });
      setLast({ ok: true, text: t("{tag} is saved on this device. It is sent when the connection is back.", { tag: v.toUpperCase() }) });
      setTag(""); setNote(""); setDamaged(false);
    };
    // while earlier scans are still waiting, new ones join the queue so the order is kept
    if (!navigator.onLine || queueRef.current.waiting.length > 0) saveForLater();
    else {
      try {
        const res = await post<{ item: StocktakeItemRow; recount: boolean }>(`/api/stocktakes/${id}/count`, input);
        const it = res.item;
        setLast({ ok: true, text: `${it.tag} · ${it.name} → ${t(RESULT[it.result][1])}${it.unexpected ? ` (${t("not on the list")})` : ""}${res.recount ? ` · ${t("counted again")}` : ""}` });
        setTag(""); setNote(""); setDamaged(false); bump();
      } catch (e) {
        if (isNetworkFailure(e)) saveForLater();
        else setLast({ ok: false, text: (e as { fields?: Record<string, string> }).fields?.tag ?? (e as { fields?: Record<string, string> }).fields?.note ?? messageOf(e) });
      }
    }
    document.getElementById("sc-tag")?.focus();
  }
  const finish = () => setConfirm({
    title: t("Finish counting?"), confirmLabel: t("Finish counting"), danger: true,
    body: <>{t("Everything not scanned yet ({n}) becomes missing. You can still scan it afterwards if it turns up.", { n: x.pending })}</>,
    onConfirm: async () => { if ((await run(() => post(`/api/stocktakes/${id}/finish-counting`), t("Counting finished."))).ok) bump(); },
  });
  const close = () => setConfirm({
    title: t("Close this count?"), confirmLabel: t("Close count"), body: <>{t("Nothing can be scanned or changed after this. The result stays as the record.")}</>,
    onConfirm: async () => { if ((await run(() => post(`/api/stocktakes/${id}/close`), t("Count closed."))).ok) bump(); },
  });

  const cols: Column<StocktakeItemRow>[] = [
    { key: "tag", header: t("Tag"), cell: (r) => <Link href={`/assets/${r.assetId}`}><b>{r.tag}</b></Link> },
    { key: "name", header: t("Asset"), cell: (r) => <>{r.name}<small className="sub">{r.categoryName}</small></> },
    { key: "res", header: t("Result"), cell: (r) => <><Badge tone={RESULT[r.result][0]}>{t(RESULT[r.result][1])}</Badge>{r.unexpected && <Badge tone="blue" dot={false}>{t("Not on the list")}</Badge>}</> },
    { key: "exp", header: t("Expected in"), className: "hide-md", cell: (r) => r.expectedLocation ?? "—" },
    { key: "fnd", header: t("Found in"), className: "hide-md", cell: (r) => r.foundLocation ?? "—" },
    { key: "by", header: t("Counted"), className: "hide-md", cell: (r) => (r.countedAt ? <>{fmtDateTime(r.countedAt)}<small className="sub">{r.countedByName}</small></> : "—") },
    { key: "rv", header: t("Resolution"), cell: (r) => r.resolution !== "None" ? <><Badge tone="green">{t(RESOLUTION[r.resolution])}</Badge>{r.resolutionNote && <small className="sub">{r.resolutionNote}</small>}</>
      : r.needsResolution && open && can("stocktake.manage") ? <Button size="sm" variant="primary" onClick={() => setResolve(r)}>{t("Resolve")}</Button> : r.needsResolution ? <Badge tone="orange">{t("To resolve")}</Badge> : "—" },
  ];

  return (
    <Require perm="stocktake.read">
      <p><Link href="/assets/stocktakes" className="link-btn"><ArrowLeft size={14} /> {t("Back to counts")}</Link></p>
      <PageHeader title={x.name} description={`${[x.scopeLocationName, x.scopeCategoryName].filter(Boolean).join(" · ") || t("Everything")} · ${t("started {date}", { date: fmtDateTime(x.startedAt) })}`}
        actions={<div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
          {open ? <Badge tone="orange">{t("Open")}</Badge> : <Badge tone="green">{t("Closed")}</Badge>}
          <a className="btn" href={`/api/stocktakes/${id}/export`} download><Download size={16} /> {t("Export CSV")}</a>
          {open && can("stocktake.manage") && x.pending > 0 && <Button onClick={finish}>{t("Finish counting")}</Button>}
          {open && can("stocktake.manage") && <Button variant="primary" onClick={close}>{t("Close count")}</Button>}
        </div>} />

      <KpiRow>
        <Tile label={t("Expected")} value={x.expected} /><Tile label={t("Found")} value={x.found} hint={t("{n}% of expected", { n: x.foundPercent })} tone="#16a34a" /><Tile label={t("Not counted")} value={x.pending} />
        <Tile label={t("Missing")} value={x.missing} tone={x.missing ? "#ef4444" : undefined} /><Tile label={t("Found elsewhere")} value={x.foundElsewhere} /><Tile label={t("Damaged")} value={x.damaged} />
        <Tile label={t("Not on the list")} value={x.unexpected} /><Tile label={t("To resolve")} value={x.unresolved} tone={x.unresolved ? "#f59e0b" : undefined} />
      </KpiRow>

      {(queue.waiting.length > 0 || queue.refused.length > 0 || !online) && (
        <Panel title={online ? t("Scans waiting to be sent") : t("You are offline")} description={online ? undefined : t("Keep scanning. Scans are saved on this device and sent in order when the connection is back.")}>
          <div role="status" className="stack">
            <p style={{ margin: 0 }}><b>{queue.waiting.length}</b> {t("saved on this device")}{syncing ? ` · ${t("sending…")}` : ""}</p>
            {queue.waiting.length > 0 && online && <div><Button size="sm" onClick={() => void sync()} disabled={syncing}>{t("Send now")}</Button></div>}
            {queue.waiting.length > 0 && <ul className="plain-list">{queue.waiting.map((w) => <li key={w.id}><code>{w.tag}</code> · {fmtDateTime(w.at)}</li>)}</ul>}
            {queue.refused.length > 0 && (
              <div role="alert" className="form-alert err">
                <b>{t("The server refused these scans")}</b>
                <ul className="plain-list">{queue.refused.map((r) => <li key={r.scan.id}><code>{r.scan.tag}</code> — {r.reason}</li>)}</ul>
                <Button size="sm" onClick={() => keep({ ...queue, refused: [] })}>{t("Dismiss")}</Button>
              </div>
            )}
          </div>
        </Panel>
      )}

      {open && can("stocktake.count") && (
        <Panel title={t("Scan")} description={t("Scan a label or an RFID tag with a scanner or the camera, or type the tag and press Enter.")}>
          <form className="stack" noValidate onSubmit={(e) => { e.preventDefault(); void scan(tag); }} aria-label={t("Scan an asset")}>
            <div className="fgrid">
              <Field label={t("Asset tag")} htmlFor="sc-tag"><TextInput id="sc-tag" data-autofocus autoComplete="off" icon={<ScanLine size={16} />} value={tag} onChange={(e) => setTag(e.target.value)} placeholder="IT-2026-000123" /></Field>
              <Field label={t("I am counting in")} htmlFor="sc-where"><SelectInput id="sc-where" value={where} options={[{ value: "", label: t("— Where it should be —") }, ...(locs.data ?? []).filter((l) => !l.archived).map((l) => ({ value: l.id, label: l.name }))]} onChange={(e) => setWhere(e.target.value)} /></Field>
            </div>
            <label className="row" style={{ gap: 8 }}><Checkbox checked={damaged} onChange={(e) => setDamaged(e.target.checked)} /> {t("It is damaged")}</label>
            {damaged && <Field label={t("What is wrong with it?")} htmlFor="sc-note" required><TextInput id="sc-note" value={note} onChange={(e) => setNote(e.target.value)} /></Field>}
            <div className="row" style={{ gap: 8, flexWrap: "wrap" }}><Button variant="primary" type="submit" disabled={!tag.trim()}>{t("Count it")}</Button></div>
            <QrScanner onScan={(v) => void scan(v)} />
            {last && <div className={`form-alert ${last.ok ? "ok" : "err"}`} role={last.ok ? "status" : "alert"}>{last.text}</div>}
          </form>
        </Panel>
      )}

      {open && can("stocktake.count") && <BulkReadPanel stocktakeId={id} locations={locs.data ?? []} onDone={() => setK((n) => n + 1)} />}

      <Panel title={t("Assets")}>
        <Tabs variant="segmented" label={t("Show")} value={filter} onChange={(f) => { setFilter(f); setPage(1); }}
          items={[{ key: "unresolved", label: t("To resolve") }, { key: "pending", label: t("Not counted") }, { key: "found", label: t("Found") }, { key: "missing", label: t("Missing") }, { key: "elsewhere", label: t("Elsewhere") }, { key: "damaged", label: t("Damaged") }, { key: "unexpected", label: t("Not on the list") }, { key: "all", label: t("All") }]} />
        <div className="fld search-f" style={{ margin: "10px 0" }}><input aria-label={t("Search assets")} placeholder={t("Search by tag or name…")} value={q} onChange={(e) => { setQ(e.target.value); setPage(1); }} /></div>
        {!items.loading && !items.error && rows.length === 0 ? <EmptyState title={t("Nothing here")} description={t("No assets match this view.")} />
          : <DataTable label={t("Count items")} columns={cols} rows={rows} rowKey={(r) => r.id} loading={items.data === undefined && items.loading} error={items.error?.message ?? null} onRetry={items.reload} />}
        {rows.length > 0 && <Pagination page={Math.min(page, pageCount)} pageCount={pageCount} onPageChange={setPage} pageSize={25} pageSizeOptions={[25]} summary={`Showing ${(page - 1) * 25 + 1}–${Math.min(page * 25, total)} of ${total} assets`} />}
      </Panel>
      <ResolveDrawer stocktakeId={id} item={resolve} onClose={() => setResolve(null)} onDone={bump} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Require>
  );
}
export default function StocktakePage() { return <Detail />; }
