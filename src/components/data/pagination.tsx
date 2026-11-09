"use client";

import { ChevronDown, ChevronLeft, ChevronRight } from "lucide-react";
import { cn } from "@/lib/cn";
import { t } from "@/i18n";

/** "Showing 1–10 of 42 users" is built by the pages in English; translate its fixed parts and the noun here. */
function tSummary(summary: string) {
  const m = summary.match(/^Showing (\d+)[–-](\d+) of (\d+)(?: (.+))?$/);
  if (m) return t("Showing {from}–{to} of {total}", { from: m[1], to: m[2], total: m[3] }) + (m[4] ? " " + t(m[4]) : "");
  const z = summary.match(/^Showing 0 (.+)$/);
  return z ? t("Showing 0") + " " + t(z[1]) : t(summary);
}

export function Pagination({ page, pageCount, onPageChange, summary, pageSize, pageSizeOptions = [10, 25, 50], onPageSizeChange }: {
  page: number; pageCount: number; onPageChange: (p: number) => void; summary: string;
  pageSize: number; pageSizeOptions?: number[]; onPageSizeChange?: (n: number) => void;
}) {
  // 1 2 3 4 5 … last
  const wanted = new Set([1, pageCount, page - 1, page, page + 1, ...(page <= 3 ? [2, 3, 4, 5] : []), ...(page >= pageCount - 2 ? [pageCount - 4, pageCount - 3, pageCount - 2, pageCount - 1] : [])]);
  const nums = [...wanted].filter((n) => n >= 1 && n <= pageCount).sort((a, b) => a - b);
  const go = (p: number) => onPageChange(Math.min(pageCount, Math.max(1, p)));
  return (
    <div className="pager">
      <span>{tSummary(summary)}</span>
      <nav className="pg" aria-label={t("Pagination")}>
        <button type="button" aria-label={t("Previous page")} disabled={page === 1} onClick={() => go(page - 1)}><ChevronLeft size={13} /></button>
        {nums.map((n, i) => <span key={n} style={{ display: "contents" }}>{i > 0 && n - nums[i - 1] > 1 && <span>...</span>}<button type="button" className={cn(page === n && "on")} aria-current={page === n ? "page" : undefined} onClick={() => go(n)}>{n}</button></span>)}
        <button type="button" aria-label={t("Next page")} disabled={page === pageCount} onClick={() => go(page + 1)}><ChevronRight size={13} /></button>
      </nav>
      <label className="rpp">{t("Rows per page")}<span className="sel">
          <select aria-label={t("Rows per page")} value={pageSize} onChange={(e) => onPageSizeChange?.(Number(e.target.value))}>
            {pageSizeOptions.map((n) => <option key={n}>{n}</option>)}
          </select>
          <ChevronDown size={13} />
        </span>
      </label>
    </div>
  );
}
