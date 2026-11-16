"use client";

import { Suspense, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Copy, Download, Nfc, Plus, Printer, Upload } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { RowMenu } from "@/components/ui/menu";
import { DataTable, type Column, type Sort } from "@/components/data/data-table";
import { Pagination } from "@/components/data/pagination";
import { FilterBar, FilterSelect, SearchBox } from "@/components/data/filter-bar";
import { EmptyState } from "@/components/data/empty-state";
import { AssetFormDrawer, paths } from "@/components/assets/asset-form-drawer";
import { AssetStatusBadge } from "@/components/assets/asset-status";
import { AssetSummaryPanel } from "@/components/assets/asset-summary";
import { ImportAssetsDrawer } from "@/components/assets/import-assets-drawer";
import { ImportTagsDrawer } from "@/components/assets/rfid";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { AssetCategory, AssetListItem, AssetLocation, Paged } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useDebounced, useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { t } from "@/i18n";

const ALL = { cat: "All categories", status: "All statuses", scope: "Active assets" };
const STATUS: Record<string, string> = { "In stock": "InStock", "In use": "InUse", "In maintenance": "InMaintenance", Lost: "Lost", Stolen: "Stolen", "Pending disposal": "PendingDisposal" };
const SORT_KEY: Record<string, string> = { tag: "tag", name: "name", warranty: "warranty", created: "created" };
const WARRANTY = () => [{ id: "expired", name: t("Expired") }, { id: "soon", name: t("Ending within 30 days") }, { id: "active", name: t("Active") }, { id: "none", name: t("No warranty date") }];

/** A drop-down over {id, name} items that keeps the id as its value (the FilterSelect underneath works on the names). */
function IdSelect({ label, all, value, onChange, items }: { label: string; all: string; value: string; onChange: (id: string) => void; items: { id: string; name: string }[] }) {
  const current = items.find((i) => i.id === value)?.name ?? all;
  return <FilterSelect label={label} value={current} onChange={(n) => onChange(n === all ? "" : (items.find((i) => i.name === n)?.id ?? ""))} options={[all, ...items.map((i) => i.name)]} />;
}

function Register() {
  const { can } = useAuth(); const router = useRouter(); const params = useSearchParams();
  // the filters live in the address bar, so a filtered list can be shared, bookmarked and survives going back from a detail page
  const [q, setQ] = useState(params.get("q") ?? ""); const dq = useDebounced(q, 250);
  const [cat, setCat] = useState(params.get("category") ?? ALL.cat);
  const [status, setStatus] = useState(Object.entries(STATUS).find(([, v]) => v === params.get("status"))?.[0] ?? ALL.status);
  const [scope, setScope] = useState(params.get("show") === "archived" ? "Archived" : ALL.scope);
  const [locId, setLocId] = useState(params.get("location") ?? ""); const [holderId, setHolderId] = useState(params.get("holder") ?? ""); const [warranty, setWarranty] = useState(params.get("warranty") ?? "");
  const [sort, setSort] = useState<Sort>(() => { const s = params.get("sort") ?? ""; const key = s.replace(/^-/, ""); return SORT_KEY[key] ? { key, dir: s.startsWith("-") ? "desc" : "asc" } : { key: "created", dir: "desc" }; });
  const [page, setPage] = useState(Math.max(1, Number(params.get("page")) || 1)); const [size, setSize] = useState([10, 25, 50, 100].includes(Number(params.get("size"))) ? Number(params.get("size")) : 25);
  const [add, setAdd] = useState(false); const [several, setSeveral] = useState(false); const [sel, setSel] = useState<string[]>([]); const [imp, setImp] = useState(false); const [tagsOpen, setTagsOpen] = useState(false); const [k, setK] = useState(0);
  const firstRun = useRef(true);
  useEffect(() => { if (firstRun.current) { firstRun.current = false; return; } setPage(1); setSel([]); }, [dq, cat, status, scope, locId, holderId, warranty, size]);
  useEffect(() => {
    const p = new URLSearchParams();
    if (dq.trim()) p.set("q", dq.trim());
    if (cat !== ALL.cat) p.set("category", cat);
    if (status !== ALL.status) p.set("status", STATUS[status]);
    if (scope === "Archived") p.set("show", "archived");
    if (locId) p.set("location", locId); if (holderId) p.set("holder", holderId); if (warranty) p.set("warranty", warranty);
    if (sort.key !== "created" || sort.dir !== "desc") p.set("sort", `${sort.dir === "desc" ? "-" : ""}${sort.key}`);
    if (page > 1) p.set("page", String(page)); if (size !== 25) p.set("size", String(size));
    const qs = p.toString(); router.replace(qs ? `/assets?${qs}` : "/assets", { scroll: false });
  }, [dq, cat, status, scope, locId, holderId, warranty, sort.key, sort.dir, page, size]); // eslint-disable-line react-hooks/exhaustive-deps

  const cats = useQuery(() => (can("asset_master.read") ? get<AssetCategory[]>("/api/asset-categories") : Promise.resolve([] as AssetCategory[])), []);
  const catId = cat === ALL.cat ? undefined : cats.data?.find((c) => c.name === cat)?.id;
  const locs = useQuery(() => (can("asset_master.read") ? get<AssetLocation[]>("/api/locations") : Promise.resolve([] as AssetLocation[])), []);
  const holders = useQuery(() => get<{ id: string; name: string }[]>("/api/assets/holders/current"), []);
  const locItems = paths(locs.data ?? []).map((p) => ({ id: p.value, name: p.label }));
  const list = useQuery(() => get<Paged<AssetListItem>>("/api/assets", {
    q: dq.trim() || undefined, categoryId: catId, status: status === ALL.status ? undefined : STATUS[status], archived: scope === "Archived" ? true : undefined,
    locationId: locId || undefined, holderId: holderId || undefined, warranty: warranty || undefined,
    sort: `${sort.dir === "desc" ? "-" : ""}${SORT_KEY[sort.key] ?? "created"}`, page, pageSize: size,
  }), [dq, catId, status, scope, locId, holderId, warranty, sort.key, sort.dir, page, size]);
  const rows = list.data?.data ?? []; const total = list.data?.total ?? 0; const pageCount = Math.max(1, Math.ceil(total / size));

  const columns: Column<AssetListItem>[] = [
    { key: "tag", header: t("Tag"), sortable: true, cell: (a) => <span className="row" style={{ gap: 8, alignItems: "center", flexWrap: "nowrap", whiteSpace: "nowrap" }}>{a.photoId ? /* eslint-disable-next-line @next/next/no-img-element */ <img src={`/api/files/${a.photoId}`} alt="" width={28} height={28} style={{ objectFit: "cover", borderRadius: 6 }} /> : <span style={{ width: 28, flex: "none" }} />}<Link href={`/assets/${a.id}`}><b>{a.tag}</b></Link></span> },
    { key: "name", header: t("Asset"), sortable: true, cell: (a) => <><Link href={`/assets/${a.id}`}><b>{a.name}</b></Link>{a.serialNo && <small className="sub">{a.serialNo}</small>}{(a.childCount ?? 0) > 0 && <small className="sub">{t("{n} parts", { n: a.childCount ?? 0 })}</small>}</> },
    { key: "cat", header: t("Category"), className: "hide-sm", cell: (a) => a.categoryName },
    { key: "status", header: t("Status"), cell: (a) => <AssetStatusBadge status={a.status} archived={a.archived} /> },
    { key: "holder", header: t("Held by"), className: "hide-md", cell: (a) => a.holderName ?? "—" },
    { key: "loc", header: t("Location"), className: "hide-md", cell: (a) => a.locationName ?? "—" },
    { key: "warranty", header: t("Warranty until"), sortable: true, className: "hide-md", cell: (a) => fmtDate(a.warrantyUntil) },
    { key: "actions", header: "", width: 44, cell: (a) => (
      <RowMenu label={t("Actions for {name}", { name: a.name })} items={[{ label: t("View details"), onSelect: () => router.push(`/assets/${a.id}`) }]} />) },
  ];

  const exportQuery = new URLSearchParams({ ...(dq.trim() ? { q: dq.trim() } : {}), ...(catId ? { categoryId: catId } : {}), ...(status !== ALL.status ? { status: STATUS[status] } : {}), ...(scope === "Archived" ? { archived: "true" } : {}), ...(locId ? { locationId: locId } : {}), ...(holderId ? { holderId } : {}), ...(warranty ? { warranty } : {}) }).toString();
  const empty = !list.loading && !list.error && rows.length === 0;
  const filtered = !!dq.trim() || cat !== ALL.cat || status !== ALL.status || scope !== ALL.scope || !!locId || !!holderId || !!warranty;
  return (
    <Require perm="assets.read">
      <PageHeader title={t("Asset Register")} description={t("Every asset, where it is and what state it is in.")}
        actions={<div className="row" style={{ gap: 8 }}>
          {can("assets.export") && <a className="btn" href={`/api/assets/export?${exportQuery}`} download><Download size={16} /> {t("Export CSV")}</a>}
          {can("assets.import") && <Button onClick={() => setImp(true)}><Upload size={16} /> {t("Import CSV")}</Button>}
          {can("assets.import") && <Button onClick={() => setTagsOpen(true)}><Nfc size={16} /> {t("Import RFID tags")}</Button>}
          {can("assets.create") && <Button onClick={() => setSeveral(true)}><Copy size={16} /> {t("Create several")}</Button>}
          {can("assets.create") && <Button variant="primary" onClick={() => setAdd(true)}><Plus size={16} /> {t("Add Asset")}</Button>}
        </div>} />
      <AssetSummaryPanel refreshKey={k} onFilter={(w) => { setWarranty(w); window.scrollTo({ top: 0 }); }} />
      <Panel>
        <FilterBar>
          <SearchBox label={t("Search assets")} placeholder={t("Search by tag, name or serial number…")} value={q} onChange={setQ} />
          <FilterSelect label={t("Category")} value={cat} onChange={setCat} options={[ALL.cat, ...(cats.data ?? []).filter((c) => !c.archived).map((c) => c.name)]} />
          <FilterSelect label={t("Status")} value={status} onChange={setStatus} options={[ALL.status, "In stock", "In use", "In maintenance", "Lost", "Stolen", "Pending disposal"]} />
          {locItems.length > 0 && <IdSelect label={t("Location")} all={t("All locations")} value={locId} onChange={setLocId} items={locItems} />}
          {(holders.data?.length ?? 0) > 0 && <IdSelect label={t("Held by")} all={t("All people")} value={holderId} onChange={setHolderId} items={holders.data ?? []} />}
          <IdSelect label={t("Warranty")} all={t("Any warranty")} value={warranty} onChange={setWarranty} items={WARRANTY()} />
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
      <ImportTagsDrawer open={tagsOpen} onClose={() => setTagsOpen(false)} onDone={() => list.reload()} />
      <ImportAssetsDrawer open={imp} onClose={() => setImp(false)} onDone={() => { list.reload(); setK((x) => x + 1); }} />
      <AssetFormDrawer open={add} onClose={() => setAdd(false)} onDone={(a) => router.push(`/assets/${a.id}`)} />
      <AssetFormDrawer open={several} bulk onClose={() => setSeveral(false)} onDone={() => undefined} onBulkDone={() => { list.reload(); setK((x) => x + 1); }} />
    </Require>
  );
}
export default function AssetRegisterPage() { return <Suspense><Register /></Suspense>; }
