"use client";

import { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Copy, Download, Plus, Printer, Upload } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { RowMenu } from "@/components/ui/menu";
import { DataTable, type Column, type Sort } from "@/components/data/data-table";
import { Pagination } from "@/components/data/pagination";
import { FilterBar, FilterSelect, SearchBox } from "@/components/data/filter-bar";
import { EmptyState } from "@/components/data/empty-state";
import { AssetFormDrawer } from "@/components/assets/asset-form-drawer";
import { AssetStatusBadge } from "@/components/assets/asset-status";
import { AssetSummaryPanel } from "@/components/assets/asset-summary";
import { ImportAssetsDrawer } from "@/components/assets/import-assets-drawer";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { AssetCategory, AssetListItem, Paged } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useDebounced, useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { t } from "@/i18n";

const ALL = { cat: "All categories", status: "All statuses", scope: "Active assets" };
const STATUS: Record<string, string> = { "In stock": "InStock", "In use": "InUse", "In maintenance": "InMaintenance", Lost: "Lost", Stolen: "Stolen", "Pending disposal": "PendingDisposal" };
const SORT_KEY: Record<string, string> = { tag: "tag", name: "name", warranty: "warranty", created: "created" };

function Register() {
  const { can } = useAuth(); const router = useRouter();
  const [q, setQ] = useState(""); const dq = useDebounced(q, 250);
  const [cat, setCat] = useState(ALL.cat); const [status, setStatus] = useState(ALL.status); const [scope, setScope] = useState(ALL.scope);
  const [sort, setSort] = useState<Sort>({ key: "created", dir: "desc" });
  const [page, setPage] = useState(1); const [size, setSize] = useState(25);
  const [add, setAdd] = useState(false); const [several, setSeveral] = useState(false); const [sel, setSel] = useState<string[]>([]); const [imp, setImp] = useState(false); const [k, setK] = useState(0);
  useEffect(() => { setPage(1); setSel([]); }, [dq, cat, status, scope, size]);

  const cats = useQuery(() => (can("asset_master.read") ? get<AssetCategory[]>("/api/asset-categories") : Promise.resolve([] as AssetCategory[])), []);
  const catId = cat === ALL.cat ? undefined : cats.data?.find((c) => c.name === cat)?.id;
  const list = useQuery(() => get<Paged<AssetListItem>>("/api/assets", {
    q: dq.trim() || undefined, categoryId: catId, status: status === ALL.status ? undefined : STATUS[status], archived: scope === "Archived" ? true : undefined,
    sort: `${sort.dir === "desc" ? "-" : ""}${SORT_KEY[sort.key] ?? "created"}`, page, pageSize: size,
  }), [dq, catId, status, scope, sort.key, sort.dir, page, size]);
  const rows = list.data?.data ?? []; const total = list.data?.total ?? 0; const pageCount = Math.max(1, Math.ceil(total / size));

  const columns: Column<AssetListItem>[] = [
    { key: "tag", header: t("Tag"), sortable: true, cell: (a) => <span className="row" style={{ gap: 8, alignItems: "center" }}>{a.photoId ? /* eslint-disable-next-line @next/next/no-img-element */ <img src={`/api/files/${a.photoId}`} alt="" width={28} height={28} style={{ objectFit: "cover", borderRadius: 6 }} /> : <span style={{ width: 28 }} />}<Link href={`/assets/${a.id}`}><b>{a.tag}</b></Link></span> },
    { key: "name", header: t("Asset"), sortable: true, cell: (a) => <><Link href={`/assets/${a.id}`}><b>{a.name}</b></Link>{a.serialNo && <small className="sub">{a.serialNo}</small>}{(a.childCount ?? 0) > 0 && <small className="sub">{t("{n} parts", { n: a.childCount ?? 0 })}</small>}</> },
    { key: "cat", header: t("Category"), className: "hide-sm", cell: (a) => a.categoryName },
    { key: "status", header: t("Status"), cell: (a) => <AssetStatusBadge status={a.status} archived={a.archived} /> },
    { key: "holder", header: t("Held by"), className: "hide-md", cell: (a) => a.holderName ?? "—" },
    { key: "loc", header: t("Location"), className: "hide-md", cell: (a) => a.locationName ?? "—" },
    { key: "warranty", header: t("Warranty until"), sortable: true, className: "hide-md", cell: (a) => fmtDate(a.warrantyUntil) },
    { key: "actions", header: "", width: 44, cell: (a) => (
      <RowMenu label={t("Actions for {name}", { name: a.name })} items={[{ label: t("View details"), onSelect: () => router.push(`/assets/${a.id}`) }]} />) },
  ];

  const exportQuery = new URLSearchParams({ ...(dq.trim() ? { q: dq.trim() } : {}), ...(catId ? { categoryId: catId } : {}), ...(status !== ALL.status ? { status: STATUS[status] } : {}), ...(scope === "Archived" ? { archived: "true" } : {}) }).toString();
  const empty = !list.loading && !list.error && rows.length === 0;
  const filtered = !!dq.trim() || cat !== ALL.cat || status !== ALL.status || scope !== ALL.scope;
  return (
    <Require perm="assets.read">
      <PageHeader title={t("Asset Register")} description={t("Every asset, where it is and what state it is in.")}
        actions={<div className="row" style={{ gap: 8 }}>
          {can("assets.export") && <a className="btn" href={`/api/assets/export?${exportQuery}`} download><Download size={16} /> {t("Export CSV")}</a>}
          {can("assets.import") && <Button onClick={() => setImp(true)}><Upload size={16} /> {t("Import CSV")}</Button>}
          {can("assets.create") && <Button onClick={() => setSeveral(true)}><Copy size={16} /> {t("Create several")}</Button>}
          {can("assets.create") && <Button variant="primary" onClick={() => setAdd(true)}><Plus size={16} /> {t("Add Asset")}</Button>}
        </div>} />
      <AssetSummaryPanel refreshKey={k} />
      <Panel>
        <FilterBar>
          <SearchBox label={t("Search assets")} placeholder={t("Search by tag, name or serial number…")} value={q} onChange={setQ} />
          <FilterSelect label={t("Category")} value={cat} onChange={setCat} options={[ALL.cat, ...(cats.data ?? []).filter((c) => !c.archived).map((c) => c.name)]} />
          <FilterSelect label={t("Status")} value={status} onChange={setStatus} options={[ALL.status, "In stock", "In use", "In maintenance", "Lost", "Stolen", "Pending disposal"]} />
          <FilterSelect label={t("Show")} value={scope} onChange={setScope} options={[ALL.scope, "Archived"]} />
        </FilterBar>
        {sel.length > 0 && (
          <div className="bulk-bar" role="region" aria-label={t("Bulk actions")}><b>{sel.length} {t("selected")}</b>
            <Button size="sm" onClick={() => router.push(`/assets/labels?ids=${sel.join(",")}`)}><Printer size={14} /> {t("Print labels")}</Button>
            <button type="button" className="link-btn" onClick={() => setSel([])}>{t("Clear")}</button></div>
        )}
        {empty
          ? <EmptyState title={filtered ? t("No assets found") : t("No assets yet")} description={filtered ? t("Try adjusting your search or filters.") : t("Register your first asset to start the register.")}
              action={!filtered && can("assets.create") ? <Button variant="primary" onClick={() => setAdd(true)}><Plus size={15} /> {t("Add Asset")}</Button> : undefined} />
          : <DataTable label={t("Assets")} columns={columns} rows={rows} rowKey={(a) => a.id} selectable selected={sel} onSelectedChange={setSel} sort={sort} onSortChange={setSort}
              loading={list.data === undefined && list.loading} error={list.error?.message ?? null} onRetry={list.reload} />}
        {rows.length > 0 && <Pagination page={Math.min(page, pageCount)} pageCount={pageCount} onPageChange={setPage} pageSize={size} onPageSizeChange={setSize} pageSizeOptions={[10, 25, 50, 100]}
          summary={`Showing ${(page - 1) * size + 1}–${Math.min(page * size, total)} of ${total} assets`} />}
      </Panel>
      <ImportAssetsDrawer open={imp} onClose={() => setImp(false)} onDone={() => { list.reload(); setK((x) => x + 1); }} />
      <AssetFormDrawer open={add} onClose={() => setAdd(false)} onDone={(a) => router.push(`/assets/${a.id}`)} />
      <AssetFormDrawer open={several} bulk onClose={() => setSeveral(false)} onDone={() => undefined} onBulkDone={() => { list.reload(); setK((x) => x + 1); }} />
    </Require>
  );
}
export default function AssetRegisterPage() { return <Suspense><Register /></Suspense>; }
