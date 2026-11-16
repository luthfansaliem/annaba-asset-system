"use client";

import { Children } from "react";
import Link from "next/link";
import { Card } from "@/components/ui/card";
import type { AnPoint, AnTrend } from "@/lib/api/types";
import { t } from "@/i18n";

export const PALETTE = ["#2563eb", "#16a34a", "#f59e0b", "#8b5cf6", "#ef4444", "#14b8a6", "#64748b", "#ec4899"];

export const money = (n: number, cur = "IDR") => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 0 }).format(n); } catch { return `${cur} ${n}`; } };
export const moneyShort = (n: number, cur = "IDR") => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, notation: "compact", maximumFractionDigits: 2 }).format(n); } catch { return `${cur} ${compact(n)}`; } };
export const compact = (n: number) => new Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 }).format(n);
const monthName = (key: string) => { const [y, m] = key.split("-").map(Number); return new Date(Date.UTC(y, m - 1, 1)).toLocaleDateString(undefined, { month: "short", timeZone: "UTC" }); };

/** A headline number. */
export function Kpi({ label, value, hint, tone, href }: { label: string; value: React.ReactNode; hint?: string; tone?: "warn" | "bad" | "good"; href?: string }) {
  const color = tone === "bad" ? "var(--red, #dc2626)" : tone === "warn" ? "var(--orange, #d97706)" : tone === "good" ? "var(--green, #15803d)" : undefined;
  // long figures ("IDR 7.57bn", "1 / 45") get a smaller size and may only break at a space, never inside a number
  const long = typeof value === "string" && value.length > 8;
  return <Card className="stat"><div style={{ minWidth: 0 }}><small>{label}</small><div className={long ? "v long" : "v"} style={{ ...(color ? { color } : {}), lineHeight: 1.15 }}>{value}</div>{hint && <div className="lbl">{href ? <Link href={href} style={{ color: "var(--blue-ink)", fontWeight: 600 }}>{hint}</Link> : hint}</div>}</div></Card>;
}
/** Up to 6 figures share one row; more are split over two even rows, so no card is left alone on a line. Narrow screens wrap freely. */
export function KpiRow({ children }: { children: React.ReactNode }) {
  const n = Children.toArray(children).length;
  return <div className="kpi-row" style={{ "--cols": n <= 6 ? Math.max(n, 1) : Math.ceil(n / 2) } as React.CSSProperties}>{children}</div>;
}

/** A titled card for one chart. */
export function ChartCard({ title, subtitle, children }: { title: string; subtitle?: string; children: React.ReactNode }) {
  return <Card className="panel"><div style={{ marginBottom: 10 }}><b>{title}</b>{subtitle && <div className="field-help" style={{ margin: 0 }}>{subtitle}</div>}</div>{children}</Card>;
}
/** Three charts per row; a short last row stretches to fill it, and four charts become two by two, so there are no empty gaps. */
export function ChartGrid({ children }: { children: React.ReactNode }) {
  const n = Children.toArray(children).length;
  return <div className={`chart-grid ${n === 4 ? "n4" : `r${n % 3}`} ${n % 2 ? "odd" : ""}`}>{children}</div>;
}
export const NoData = () => <p className="muted" style={{ margin: 0 }}>{t("Nothing to show yet.")}</p>;

/** Horizontal bars with the numbers beside them. Works with any label/value list; `format` turns a value into text. */
export function BarList({ items, label, format = (n: number) => String(n), colors }: { items: { label: string; value: number }[]; label: string; format?: (n: number) => string; colors?: string[] }) {
  const rows = items.filter((i) => i.value > 0);
  if (rows.length === 0) return <NoData />;
  const max = Math.max(...rows.map((r) => r.value));
  return (
    <ul role="list" aria-label={label} style={{ listStyle: "none", margin: 0, padding: 0, display: "grid", gap: 8 }}>
      {rows.map((r, i) => (
        <li key={r.label} style={{ display: "grid", gap: 2 }}>
          <div style={{ display: "flex", justifyContent: "space-between", alignItems: "baseline", gap: 12, fontSize: 13 }}><span style={{ overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", minWidth: 0 }}>{r.label}</span><b style={{ flex: "none" }}>{format(r.value)}</b></div>
          <div style={{ height: 8, borderRadius: 4, background: "var(--line, #e5e7eb)" }} aria-hidden><div style={{ width: `${Math.max(2, (r.value / max) * 100)}%`, height: "100%", borderRadius: 4, background: (colors ?? PALETTE)[i % (colors ?? PALETTE).length] }} /></div>
        </li>
      ))}
    </ul>
  );
}

/** Columns per month, one or two series side by side. Every column has a text equivalent in its tooltip and in the hidden table. */
export function Columns({ series, label, format = (n: number) => String(n), height = 170 }: { series: { name: string; color: string; points: AnPoint[] }[]; label: string; format?: (n: number) => string; height?: number }) {
  const labels = series[0]?.points.map((p) => p.label) ?? [];
  const max = Math.max(1, ...series.flatMap((s) => s.points.map((p) => p.value)));
  if (labels.length === 0 || series.every((s) => s.points.every((p) => p.value === 0))) return <NoData />;
  const W = 560, L = 6, B = 22, T = 8; const slot = (W - L) / labels.length; const bw = Math.min(26, (slot - 6) / series.length);
  return (
    <>
      <svg viewBox={`0 0 ${W} ${height}`} width="100%" role="img" aria-label={label}>
        {[0, 0.5, 1].map((f) => <line key={f} x1={L} x2={W} y1={T + (height - T - B) * (1 - f)} y2={T + (height - T - B) * (1 - f)} style={{ stroke: "var(--line)" }} />)}
        {labels.map((l, i) => (
          <g key={l}>
            {series.map((s, k) => {
              const v = s.points[i]?.value ?? 0; const h = (height - T - B) * (v / max); const x = L + i * slot + (slot - bw * series.length) / 2 + k * bw;
              return <rect key={s.name} x={x} y={T + (height - T - B) - h} width={bw - 2} height={Math.max(v > 0 ? 2 : 0, h)} rx={3} fill={s.color}><title>{`${s.name} · ${monthName(l)}: ${format(v)}`}</title></rect>;
            })}
            <text x={L + i * slot + slot / 2} y={height - 6} fontSize="10" textAnchor="middle" style={{ fill: "var(--ink-strong)" }}>{monthName(l)}</text>
          </g>
        ))}
        <text x={W} y={T + 8} fontSize="10" textAnchor="end" style={{ fill: "var(--muted)" }}>{format(max)}</text>
      </svg>
      <div className="sr-only"><table aria-label={label}><thead><tr><th>{t("Month")}</th>{series.map((s) => <th key={s.name}>{s.name}</th>)}</tr></thead><tbody>{labels.map((l, i) => <tr key={l}><td>{l}</td>{series.map((s) => <td key={s.name}>{format(s.points[i]?.value ?? 0)}</td>)}</tr>)}</tbody></table></div>
      {series.length > 1 && <div className="legend">{series.map((s) => <span key={s.name}><i style={{ background: s.color }} />{s.name}</span>)}</div>}
    </>
  );
}

/** A line over months (area under it), for things that carry over from one month to the next, like book value. */
export function Trendline({ points, label, color = PALETTE[0], format = (n: number) => String(n), height = 170, noDates = false }: { points: AnPoint[]; label: string; color?: string; format?: (n: number) => string; height?: number; noDates?: boolean }) {
  const nm = (l: string) => (noDates ? (l.length > 12 ? l.slice(0, 11) + "…" : l) : monthName(l));
  if (points.length === 1) return <div className="single-point"><div className="v">{format(points[0].value)}</div><small>{noDates ? points[0].label : monthName(points[0].label)} · {t("The trend appears from the second point on.")}</small></div>;
  if (points.length < 2 || points.every((p) => p.value === 0)) return <NoData />;
  const W = 560, L = 6, B = 22, T = 10; const vals = points.map((p) => p.value); const min = Math.min(...vals); const max = Math.max(...vals); const span = max - min || 1;
  const x = (i: number) => L + (i * (W - L - 6)) / (points.length - 1); const y = (v: number) => T + (height - T - B) * (1 - (v - min) / span);
  const line = points.map((p, i) => `${i === 0 ? "M" : "L"}${x(i)} ${y(p.value)}`).join(" ");
  return (
    <>
      <svg viewBox={`0 0 ${W} ${height}`} width="100%" role="img" aria-label={label}>
        <path d={`${line} L${x(points.length - 1)} ${height - B} L${x(0)} ${height - B} Z`} fill={color} opacity={0.12} />
        <path d={line} fill="none" stroke={color} strokeWidth={2.5} strokeLinecap="round" strokeLinejoin="round" />
        {points.map((p, i) => <circle key={p.label} cx={x(i)} cy={y(p.value)} r={3} fill={color}><title>{`${noDates ? p.label : monthName(p.label)}: ${format(p.value)}`}</title></circle>)}
        {points.map((p, i) => (i % 2 === 0 || i === points.length - 1) && <text key={p.label} x={x(i)} y={height - 6} fontSize="10" textAnchor={i === 0 ? "start" : i === points.length - 1 ? "end" : "middle"} style={{ fill: "var(--ink-strong)" }}>{nm(p.label)}</text>)}
      </svg>
      <div style={{ display: "flex", justifyContent: "space-between", fontSize: 12 }}><span>{format(points[0].value)}</span><span>{format(points[points.length - 1].value)}</span></div>
    </>
  );
}

/** Several currencies or kinds as separate lines of columns: one chart per series name. */
export function TrendColumns({ trends, label, format }: { trends: AnTrend[]; label: string; format?: (n: number) => string }) {
  if (trends.length === 0) return <NoData />;
  return <>{trends.map((tr, i) => <div key={tr.name}><small>{tr.name}</small><Columns series={[{ name: tr.name, color: PALETTE[i % PALETTE.length], points: tr.points }]} label={`${label} (${tr.name})`} format={format} /></div>)}</>;
}

/** A single percentage as a bar. Progress is neutral blue (half-way is not a problem); `graded` colours it as a score (green / amber / red). */
export function Gauge({ percent, label, graded = false }: { percent: number; label: string; graded?: boolean }) {
  const p = Math.max(0, Math.min(100, percent));
  const color = !graded ? (p >= 100 ? "#16a34a" : PALETTE[0]) : p >= 95 ? "#16a34a" : p >= 80 ? "#f59e0b" : "#ef4444";
  return <div role="progressbar" aria-valuenow={p} aria-valuemin={0} aria-valuemax={100} aria-label={label} style={{ height: 10, borderRadius: 5, background: "var(--line, #e5e7eb)", marginTop: 8 }}><div style={{ width: `${p}%`, height: "100%", borderRadius: 5, background: color }} /></div>;
}
