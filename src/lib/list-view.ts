"use client";

import { useEffect, useMemo, useState } from "react";

/** Value of a filter that lets every row through. */
export const ALL = "__all__";

export type ListViewOptions<T> = {
  /** the text a search looks in (everything a person might type: name, tag, serial…) */
  text?: (row: T) => string;
  /** named filters: each maps a row to the value it is compared with; the choices are the distinct values found in the rows */
  filters?: Record<string, (row: T) => string>;
  pageSize?: number;
};

/**
 * Search, filter and page a list that was loaded whole (the screens whose endpoint returns an array, not one page).
 * Lists that can grow without limit use the server's own paging instead (the register, users, audit…).
 */
export function useListView<T>(rows: T[] | undefined, opts: ListViewOptions<T> = {}) {
  const { text, filters = {}, pageSize = 25 } = opts;
  const [q, setQ] = useState("");
  const [picked, setPicked] = useState<Record<string, string>>({});
  const [page, setPage] = useState(1);
  const [size, setSize] = useState(pageSize);
  const all = useMemo(() => rows ?? [], [rows]);
  const needle = q.trim().toLowerCase();

  const filtered = useMemo(() => all.filter((r) =>
    (!needle || (text?.(r) ?? "").toLowerCase().includes(needle))
    && Object.entries(picked).every(([k, v]) => v === ALL || !v || filters[k]?.(r) === v)), [all, needle, picked]); // eslint-disable-line react-hooks/exhaustive-deps

  // the choices of each filter, from what is actually in the list
  const choices = useMemo(() => Object.fromEntries(Object.entries(filters).map(([k, f]) => [k, [...new Set(all.map(f).filter(Boolean))].sort((a, b) => a.localeCompare(b))])) as Record<string, string[]>, [all]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => { setPage(1); }, [needle, picked, size]);
  const pageCount = Math.max(1, Math.ceil(filtered.length / size));
  const current = Math.min(page, pageCount);
  const pageRows = filtered.slice((current - 1) * size, current * size);
  const from = filtered.length === 0 ? 0 : (current - 1) * size + 1;
  const to = Math.min(current * size, filtered.length);

  return {
    q, setQ, picked, setPick: (key: string, value: string) => setPicked((p) => ({ ...p, [key]: value })), choices,
    page: current, setPage, pageCount, size, setSize, pageRows, total: filtered.length, loaded: all.length, from, to,
    /** a search or filter is narrowing the list */
    narrowed: !!needle || Object.values(picked).some((v) => v && v !== ALL),
    clear: () => { setQ(""); setPicked({}); },
  };
}
export type ListView<T> = ReturnType<typeof useListView<T>>;

/** After the last row of a page is dealt with (approved, removed), step back to the last page that still has rows. */
export function useClampPage(total: number | undefined, size: number, page: number, setPage: (p: number) => void) {
  useEffect(() => { if (total !== undefined && total > 0 && (page - 1) * size >= total) setPage(Math.max(1, Math.ceil(total / size))); }, [total, size, page, setPage]);
}

/** A long list shown a few at a time, with a button for the next few (history timelines, activity feeds). */
export function useShowMore<T>(rows: T[] | undefined, step = 20) {
  const [n, setN] = useState(step);
  const all = rows ?? [];
  return { shown: all.slice(0, n), total: all.length, remaining: Math.max(0, all.length - n), step, showMore: () => setN((x) => x + step) };
}
export type ShowMoreState<T> = ReturnType<typeof useShowMore<T>>;
