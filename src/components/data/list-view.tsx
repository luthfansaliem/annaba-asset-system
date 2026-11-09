"use client";

import { Button } from "@/components/ui/button";
import { FilterBar, FilterSelect, SearchBox } from "@/components/data/filter-bar";
import { Pagination } from "@/components/data/pagination";
import { ALL, type ListView, type ShowMoreState } from "@/lib/list-view";
import { t } from "@/i18n";

/** Search box plus one drop-down per named filter. `filters` maps a filter name to its label; "All …" is the first choice. */
export function ListBar<T>({ view, label, placeholder, filters = {} }: { view: ListView<T>; label: string; placeholder?: string; filters?: Record<string, string> }) {
  return (
    <FilterBar>
      <SearchBox label={label} placeholder={placeholder ?? t("Search…")} value={view.q} onChange={view.setQ} />
      {Object.entries(filters).map(([key, title]) => {
        const all = t("All {name}", { name: title.toLowerCase() });
        const value = view.picked[key];
        return (
          <FilterSelect key={key} label={title} value={!value || value === ALL ? all : value}
            onChange={(v) => view.setPick(key, v === all ? ALL : v)} options={[all, ...(view.choices[key] ?? [])]} />
        );
      })}
    </FilterBar>
  );
}

/** The paging line under a list; it only appears once there is more than the smallest page to show. */
export function ListPager<T>({ view, noun, sizes = [10, 25, 50, 100] }: { view: ListView<T>; noun: string; sizes?: number[] }) {
  if (view.total <= sizes[0]) return null;
  return (
    <Pagination page={view.page} pageCount={view.pageCount} onPageChange={view.setPage} pageSize={view.size} onPageSizeChange={view.setSize} pageSizeOptions={sizes}
      summary={`Showing ${view.from}–${view.to} of ${view.total} ${noun}`} />
  );
}

/** The paging line under a list the server pages (the page number goes in the request). Only appears when there is more than one page. */
export function ServerPager({ page, size, total, onPage, noun }: { page: number; size: number; total: number; onPage: (p: number) => void; noun: string }) {
  if (total <= size) return null;
  const pageCount = Math.max(1, Math.ceil(total / size)); const p = Math.min(page, pageCount);
  return <Pagination page={p} pageCount={pageCount} onPageChange={onPage} pageSize={size} pageSizeOptions={[size]} summary={`Showing ${(p - 1) * size + 1}–${Math.min(p * size, total)} of ${total} ${noun}`} />;
}

/** The button under a long list that reveals the next few. */
export function ShowMore<T>({ more }: { more: ShowMoreState<T> }) {
  if (more.remaining <= 0) return null;
  return (
    <div style={{ textAlign: "center", marginTop: 12 }}>
      <Button onClick={more.showMore}>{t("Show {n} more", { n: Math.min(more.step, more.remaining) })} · {t("{n} left", { n: more.remaining })}</Button>
    </div>
  );
}
