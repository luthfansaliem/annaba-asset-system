"use client";

import { FileButton } from "@/components/ui/file-button";
import { useEffect, useRef, useState } from "react";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { Panel } from "@/components/ui/card";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get, post } from "@/lib/api/client";
import type { AssetDetail, AssetLocation, CountBatchResult, IdentifierItem, PairImportResult } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const MAX_BYTES = 200_000;

/** Splits pasted or uploaded text into rows of cells (comma, semicolon, tab or space separated), dropping blank lines. */
const rowsOf = (text: string) => text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean).map((l) => l.split(/[,;\t]| {2,}/).map((c) => c.trim()));

/** The tag on one asset: its current RFID code, the ones it replaced, and the buttons to pair or retire (docs/asset-management/14-rfid-design.md). */
export function IdentifiersPanel({ asset, canEdit, refreshKey }: { asset: AssetDetail; canEdit: boolean; refreshKey: number }) {
  const run = useRun(); const [tick, setTick] = useState(0);
  const q = useQuery(() => get<IdentifierItem[]>(`/api/assets/${asset.id}/identifiers`), [asset.id, refreshKey, tick]);
  const [open, setOpen] = useState(false); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  const active = q.data?.find((i) => i.status === "Active"); const retired = q.data?.filter((i) => i.status === "Retired") ?? [];
  const retire = (i: IdentifierItem) => setConfirm({
    title: t("Retire this tag?"), danger: true, confirmLabel: t("Retire"),
    body: <>{t("The code {code} will no longer identify this asset, and it can't be used on another asset. Use this when the chip is lost or destroyed.", { code: i.value })}</>,
    onConfirm: async () => { if ((await run(() => post(`/api/assets/${asset.id}/identifiers/${i.id}/retire`), t("Tag retired."))).ok) setTick((n) => n + 1); },
  });
  return (
    <Panel title={t("RFID tag")} description={t("The chip on this asset. Reading it identifies the asset; it never changes anything about it.")}
      actions={canEdit && !asset.archived ? <Button size="sm" onClick={() => setOpen(true)}>{active ? t("Replace tag") : t("Pair tag")}</Button> : undefined}>
      {q.error ? <ErrorState message={q.error.message} onRetry={q.reload} /> : !q.data ? <SkeletonRows rows={1} /> : (
        <>
          {active
            ? <div className="row" style={{ gap: 12, justifyContent: "space-between" }}>
                <span><code>{active.value}</code><small className="sub">{t("Paired {date}", { date: fmtDateTime(active.createdAt) })}{active.createdByName ? ` · ${active.createdByName}` : ""}</small></span>
                {canEdit && !asset.archived && <Button size="sm" variant="danger-outline" onClick={() => retire(active)}>{t("Retire")}</Button>}
              </div>
            : <p className="muted">{t("No RFID tag is paired with this asset.")}</p>}
          {retired.length > 0 && (
            <details style={{ marginTop: 12 }}>
              <summary>{t("{n} replaced or retired", { n: retired.length })}</summary>
              <ul className="mini-list">{retired.map((i) => <li key={i.id}><div><code>{i.value}</code><small>{t("Retired {date}", { date: i.retiredAt ? fmtDateTime(i.retiredAt) : "—" })}</small></div><Badge tone="gray">{t("Retired")}</Badge></li>)}</ul>
            </details>
          )}
        </>
      )}
      <PairDrawer open={open} asset={asset} replacing={!!active} onClose={() => setOpen(false)} onDone={() => setTick((n) => n + 1)} />
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </Panel>
  );
}

function PairDrawer({ open, asset, replacing, onClose, onDone }: { open: boolean; asset: AssetDetail; replacing: boolean; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const [epc, setEpc] = useState(""); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setEpc(""); setErr(""); } }, [open]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setErr(""); setBusy(true);
    const r = await run(() => post(`/api/assets/${asset.id}/identifiers`, { epc }), t("Tag paired."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(); } else setErr(r.fields?.epc ?? r.error); // a validation error carries the real reason in its field, the message itself is generic
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={replacing ? t("Replace tag") : t("Pair tag")} description={`${asset.tag} · ${asset.name}`}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="pair-form" disabled={busy || !epc.trim()}>{busy ? t("Saving…") : replacing ? t("Replace tag") : t("Pair tag")}</Button></>}>
      <form id="pair-form" className="stack" noValidate onSubmit={submit}>
        {err && <div className="form-alert err" role="alert">{err}</div>}
        <Field label={t("Tag code")} htmlFor="rf-epc" error={undefined}><TextInput id="rf-epc" data-autofocus autoComplete="off" value={epc} onChange={(e) => setEpc(e.target.value)} placeholder="E2801160600002040E1C2A3B" /></Field>
        <p className="field-help">{t("Read the tag with a reader in keyboard mode, or type its code, then press Enter. A tag code is 8 to 64 hexadecimal characters.")}</p>
        {replacing && <p className="field-help">{t("The current tag is retired and can't be used again.")}</p>}
      </form>
    </Overlay>
  );
}

/** Pair many tags from a list of (asset tag, tag code). The file is checked first; it is only saved when every row is right. */
export function ImportTagsDrawer({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: () => void }) {
  const run = useRun(); const fileRef = useRef<HTMLInputElement>(null);
  const [text, setText] = useState(""); const [check, setCheck] = useState<PairImportResult | null>(null); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setText(""); setCheck(null); setErr(""); } }, [open]);
  const rows = () => rowsOf(text).filter((c, i) => !(i === 0 && /^(asset[_ ]?)?tag$/i.test(c[0] ?? ""))).map((c) => ({ tag: c[0] ?? "", epc: c[1] ?? "" }));
  async function pick(e: React.ChangeEvent<HTMLInputElement>) {
    const f = e.target.files?.[0]; setCheck(null); setErr(""); if (!f) return;
    if (f.size > MAX_BYTES) { setErr(t("The file is larger than 200 KB.")); return; }
    setText(await f.text());
  }
  async function send(dryRun: boolean) {
    setErr(""); const r = rows(); if (r.length === 0) { setErr(t("Add at least one row: the asset tag, then the tag code.")); return; }
    setBusy(true);
    const res = await run(() => post<PairImportResult>("/api/assets/identifiers/import", { rows: r, dryRun }), undefined, { silent: true });
    setBusy(false);
    if (!res.ok) { setErr(res.fields?.rows ?? res.error); return; }
    if (dryRun) setCheck(res.data); else { onDone(); onClose(); }
  }
  const bad = check?.rows.filter((x) => x.result === "error") ?? [];
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t("Import RFID tags")} description={t("One line per asset: the asset tag, then the tag code. Nothing is saved until you check the list and confirm.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button>
        <Button onClick={() => void send(true)} disabled={busy}>{t("Check")}</Button>
        <Button variant="primary" onClick={() => void send(false)} disabled={busy || !check || check.errors > 0}>{t("Pair {n} tags", { n: check?.ok ?? 0 })}</Button></>}>
      <div className="stack">
        {err && <div className="form-alert err" role="alert">{err}</div>}
        <Field label={t("List")} htmlFor="it-text"><textarea id="it-text" rows={8} className="textarea" value={text} onChange={(e) => { setText(e.target.value); setCheck(null); }} placeholder={"IT-2026-000001, E2801160600002040E1C2A3B\nIT-2026-000002, E2801160600002040E1C2A3C"} /></Field>
        <div><FileButton ref={fileRef} accept=".csv,.txt,text/csv,text/plain" onChange={pick} ariaLabel={t("Choose a file")} /></div>
        {check && (
          <div className={`form-alert ${check.errors ? "err" : "ok"}`} role="status">
            {check.errors ? t("{n} rows need fixing; nothing will be saved until they are.", { n: check.errors }) : t("All {n} rows are fine.", { n: check.ok })}
            {bad.length > 0 && <ul className="mini-list">{bad.slice(0, 20).map((x) => <li key={x.line}><div><strong>{t("Line {n}", { n: x.line })}: {x.tag || "—"}</strong><small>{x.reason}</small></div></li>)}</ul>}
          </div>
        )}
      </div>
    </Overlay>
  );
}

/** Count many tags in one go, from a handheld reader's list (paste it or upload the file it exports). */
export function BulkReadPanel({ stocktakeId, locations, onDone }: { stocktakeId: string; locations: AssetLocation[]; onDone: () => void }) {
  const run = useRun(); const [text, setText] = useState(""); const [where, setWhere] = useState(""); const [busy, setBusy] = useState(false);
  const [err, setErr] = useState(""); const [res, setRes] = useState<CountBatchResult | null>(null);
  async function pick(e: React.ChangeEvent<HTMLInputElement>) {
    const f = e.target.files?.[0]; setErr(""); if (!f) return;
    if (f.size > MAX_BYTES) { setErr(t("The file is larger than 200 KB.")); return; }
    setText(await f.text());
  }
  async function send() {
    setErr(""); setRes(null);
    const reads = rowsOf(text).map((c) => ({ epc: c[0] ?? "", at: c[1] && !Number.isNaN(Date.parse(c[1])) ? new Date(c[1]).toISOString() : undefined })).filter((r) => r.epc);
    if (reads.length === 0) { setErr(t("Paste at least one tag code.")); return; }
    setBusy(true);
    const r = await run(() => post<CountBatchResult>(`/api/stocktakes/${stocktakeId}/count-batch`, { reads, locationId: where || null }), undefined, { silent: true });
    setBusy(false);
    if (!r.ok) { setErr(r.fields?.reads ?? r.error); return; }
    setRes(r.data); setText(""); onDone();
  }
  return (
    <Panel title={t("Read many tags")} description={t("Paste the list a handheld reader exported (one tag code per line, optionally with a time), or choose its file. Each tag is counted like a scan.")}>
      <div className="stack">
        <div className="fgrid">
          <Field label={t("Tag codes")} htmlFor="bk-text"><textarea id="bk-text" rows={5} className="textarea" value={text} onChange={(e) => setText(e.target.value)} placeholder={"E2801160600002040E1C2A3B\nE2801160600002040E1C2A3C"} /></Field>
          <Field label={t("I am counting in")} htmlFor="bk-where"><SelectInput id="bk-where" value={where} options={[{ value: "", label: t("— Where it should be —") }, ...locations.filter((l) => !l.archived).map((l) => ({ value: l.id, label: l.name }))]} onChange={(e) => setWhere(e.target.value)} /></Field>
        </div>
        <div className="row" style={{ gap: 8, flexWrap: "wrap" }}>
          <Button variant="primary" onClick={() => void send()} disabled={busy || !text.trim()}>{busy ? t("Counting…") : t("Count these tags")}</Button>
          <FileButton accept=".csv,.txt,text/csv,text/plain" onChange={pick} ariaLabel={t("Choose a file")} />
        </div>
        {err && <div className="form-alert err" role="alert">{err}</div>}
        {res && (
          <div className="form-alert ok" role="status">
            {t("{counted} counted ({recounted} again, {unexpected} not on the list). {unknown} not recognised.", { counted: res.counted, recounted: res.recounted, unexpected: res.unexpected, unknown: res.unknown.length })}
            {res.unknown.length > 0 && <small className="sub">{res.unknown.slice(0, 10).join(", ")}{res.unknown.length > 10 ? "…" : ""}</small>}
            {res.refused.length > 0 && <ul className="mini-list">{res.refused.slice(0, 10).map((x) => <li key={x.epc}><div><strong>{x.epc}</strong><small>{x.reason}</small></div></li>)}</ul>}
          </div>
        )}
      </div>
    </Panel>
  );
}
