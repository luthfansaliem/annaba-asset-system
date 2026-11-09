"use client";

import { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Printer } from "lucide-react";
import QRCode from "qrcode";
import { PageHeader } from "@/components/page-header";
import { Button } from "@/components/ui/button";
import { Panel } from "@/components/ui/card";
import { DataTable, type Column } from "@/components/data/data-table";
import { FilterBar, SearchBox } from "@/components/data/filter-bar";
import { ServerPager } from "@/components/data/list-view";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { AssetDetail, AssetListItem, Paged } from "@/lib/api/types";
import { useDebounced, useQuery } from "@/lib/hooks";
import { t } from "@/i18n";

type Label = { tag: string; name: string; category: string; qr: string };
const MAX = 100;
const PAGE = 25;

/** Pick the assets to print labels for: search the register, tick rows (the ticks are kept while paging), then prepare the sheet. */
function Picker() {
  const router = useRouter();
  const [q, setQ] = useState(""); const dq = useDebounced(q, 250); const [page, setPage] = useState(1); const [sel, setSel] = useState<string[]>([]);
  useEffect(() => { setPage(1); }, [dq]);
  const list = useQuery(() => get<Paged<AssetListItem>>("/api/assets", { q: dq.trim() || undefined, page, pageSize: PAGE, sort: "tag" }), [dq, page]);
  const rows = list.data?.data ?? []; const total = list.data?.total ?? 0;
  const cols: Column<AssetListItem>[] = [
    { key: "tag", header: t("Tag"), cell: (a) => <b>{a.tag}</b> },
    { key: "name", header: t("Asset"), cell: (a) => <>{a.name}{a.serialNo && <small className="sub">{a.serialNo}</small>}</> },
    { key: "cat", header: t("Category"), className: "hide-sm", cell: (a) => a.categoryName },
    { key: "loc", header: t("Location"), className: "hide-md", cell: (a) => a.locationName ?? "—" },
  ];
  // ticks on this page replace this page's part of the selection; ticks made on other pages stay
  const onSelect = (keys: string[]) => setSel((prev) => [...prev.filter((id) => !rows.some((r) => r.id === id)), ...keys]);
  return (
    <Panel title={t("Choose assets")} description={t("Search, tick the assets and prepare their labels. Up to {n} at a time.", { n: MAX })}>
      <FilterBar><SearchBox label={t("Search assets")} placeholder={t("Search by tag, name or serial number…")} value={q} onChange={setQ} /></FilterBar>
      <DataTable label={t("Assets")} columns={cols} rows={rows} rowKey={(a) => a.id} selectable selected={sel} onSelectedChange={onSelect}
        emptyMessage={t("No assets found")} loading={list.data === undefined && list.loading} error={list.error?.message ?? null} onRetry={list.reload} />
      <ServerPager page={page} size={PAGE} total={total} onPage={setPage} noun={t("assets")} />
      <div className="row" style={{ gap: 10, marginTop: 14, justifyContent: "space-between" }}>
        <span className="muted">{sel.length > MAX ? t("Choose at most {n} assets.", { n: MAX }) : `${sel.length} ${t("selected")}`}</span>
        <span className="row" style={{ gap: 8 }}>
          {sel.length > 0 && <button type="button" className="link-btn" onClick={() => setSel([])}>{t("Clear")}</button>}
          <Button variant="primary" disabled={sel.length === 0 || sel.length > MAX} onClick={() => router.push(`/assets/labels?ids=${sel.join(",")}`)}><Printer size={16} /> {t("Prepare labels")}</Button>
        </span>
      </div>
    </Panel>
  );
}

/** AST-010 — printable QR labels. The QR holds `{origin}/a/{tag}`; scanning it with a phone opens the asset once signed in. */
function Labels() {
  const ids = (useSearchParams().get("ids") ?? "").split(",").filter(Boolean).slice(0, MAX);
  const [labels, setLabels] = useState<Label[] | null>(null); const [err, setErr] = useState<string | null>(null);
  useEffect(() => {
    if (ids.length === 0) return;
    let live = true;
    Promise.all(ids.map((id) => get<AssetDetail>(`/api/assets/${id}`))).then(async (list) => {
      const out = await Promise.all(list.map(async (a) => ({ tag: a.tag, name: a.name, category: a.categoryName, qr: await QRCode.toDataURL(`${window.location.origin}/a/${encodeURIComponent(a.tag)}`, { margin: 1, width: 240, errorCorrectionLevel: "M" }) })));
      if (live) setLabels(out);
    }, (e: Error) => live && setErr(e.message));
    return () => { live = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ids.join(",")]);
  const chosen = ids.length > 0;
  return (
    <Require perm="assets.read">
      <div className="no-print"><PageHeader title={t("Asset labels")} description={t("Print and stick one on each asset. Scanning the code opens the asset.")}
        actions={chosen ? <div className="row" style={{ gap: 8 }}>
          <Link className="btn" href="/assets/labels">{t("Choose other assets")}</Link>
          <Button variant="primary" disabled={!labels?.length} onClick={() => window.print()}><Printer size={16} /> {t("Print")}</Button>
        </div> : undefined} /></div>
      {!chosen ? <div className="no-print"><Picker /></div>
        : err ? <ErrorState message={err} /> : !labels ? <SkeletonRows rows={3} /> : (
        <div className="label-sheet">{labels.map((l) => (
          <figure key={l.tag} className="asset-label">
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img src={l.qr} alt={`QR ${l.tag}`} width={96} height={96} />
            <figcaption><b>{l.tag}</b><span>{l.name}</span><small>{l.category}</small></figcaption>
          </figure>))}</div>
      )}
    </Require>
  );
}
export default function LabelsPage() { return <Suspense><Labels /></Suspense>; }
