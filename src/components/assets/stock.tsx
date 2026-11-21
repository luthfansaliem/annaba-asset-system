"use client";

import { useEffect, useState } from "react";
import { Overlay } from "@/components/ui/overlay";
import { Button } from "@/components/ui/button";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Field, SelectInput, TextInput } from "@/components/ui/field";
import { get, post, put } from "@/lib/api/client";
import type { AssetCostCenter, AssetLocation, HolderOption, Paged, StockItemDetail, StockItemRow, StockMovementKind, StockSummary } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useDebounced, useQuery } from "@/lib/hooks";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

/** "12" / "2.5" in the reader's number format, with the unit. */
export const qtyText = (n: number, unit?: string) => `${new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 }).format(n)}${unit ? ` ${unit}` : ""}`;
export const money = (n: number, cur: string) => { try { return new Intl.NumberFormat(undefined, { style: "currency", currency: cur, maximumFractionDigits: 0 }).format(n); } catch { return `${cur} ${n}`; } };

const KIND: Record<StockMovementKind, { label: string; tone: BadgeTone }> = {
  Receipt: { label: "Received", tone: "green" }, Issue: { label: "Handed out", tone: "blue" }, TransferOut: { label: "Moved out", tone: "gray" }, TransferIn: { label: "Moved in", tone: "gray" }, Adjustment: { label: "Count correction", tone: "orange" },
};
export function MovementBadge({ kind }: { kind: StockMovementKind }) { const k = KIND[kind]; return <Badge tone={k.tone}>{t(k.label)}</Badge>; }
export function LowBadge({ low }: { low: boolean }) { return low ? <Badge tone="red">{t("Low stock")}</Badge> : <Badge tone="green">{t("Enough")}</Badge>; }

/** The standard groups, always offered; groups already in use are added to them, and "Other…" lets GA add a new one. */
export const GROUP_SUGGESTIONS = ["ATK", "APD", "Mess", "Kebersihan", "Pantry"];
const OTHER = "__other";

/** New item or edit. Code, name, group (free text with suggestions), unit and reorder level. */
export function StockItemDrawer({ open, item, notes, onClose, onDone }: { open: boolean; item: StockItemRow | null; notes?: string | null; onClose: () => void; onDone: (d: StockItemDetail) => void }) {
  const run = useRun();
  const [code, setCode] = useState(""); const [name, setName] = useState(""); const [group, setGroup] = useState("ATK"); const [unit, setUnit] = useState("pcs"); const [min, setMin] = useState("0"); const [note, setNote] = useState("");
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  const [newGroup, setNewGroup] = useState(false);
  const used = useQuery(() => (open ? get<StockSummary>("/api/stock/summary").then((x) => x.groups).catch(() => [] as string[]) : Promise.resolve([] as string[])), [open]);
  const groups = [...new Set([...GROUP_SUGGESTIONS, ...(used.data ?? []), ...(item ? [item.group] : [])])];
  useEffect(() => {
    if (!open) return;
    setErr({}); setForm(""); setNewGroup(false);
    if (item) { setCode(item.code); setName(item.name); setGroup(item.group); setUnit(item.unit); setMin(String(item.minQty)); setNote(notes ?? ""); }
    else { setCode(""); setName(""); setGroup("ATK"); setUnit("pcs"); setMin("0"); setNote(""); }
  }, [open, item, notes]);
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {};
    if (code.trim().length < 2) n.code = t("Use 2–30 letters, digits, dashes or dots.");
    if (name.trim().length < 2) n.name = t("Use 2–200 characters.");
    if (group.trim().length < 2) n.group = t("Use 2–60 characters (e.g. ATK, APD, Mess).");
    if (!unit.trim()) n.unit = t("Say the unit (e.g. pcs, box, pair).");
    if (!(Number(min) >= 0)) n.minQty = t("Use 0 or more.");
    setErr(n); if (Object.keys(n).length) return;
    const body = { code: code.trim(), name: name.trim(), group: group.trim(), unit: unit.trim(), minQty: Number(min), notes: note.trim() || null, version: item?.version };
    setBusy(true);
    const r = await run(() => (item ? put<StockItemDetail>(`/api/stock/items/${item.id}`, body) : post<StockItemDetail>("/api/stock/items", body)), t("Item saved."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(r.data); return; }
    const fe = r.fields ?? {}; setErr({ code: fe.code ?? "", name: fe.name ?? "", group: fe.group ?? "", unit: fe.unit ?? "", minQty: fe.minQty ?? "" });
    setForm([r.error, fe.notes].filter(Boolean).join(" "));
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={item ? t("Edit item") : t("New stock item")} description={t("Stationery, protective equipment, mess and cleaning supplies kept in stock.")}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="stock-item-form" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></>}>
      <form id="stock-item-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        <div className="fgrid">
          <Field label={t("Code")} htmlFor="si-code" required error={err.code}><TextInput id="si-code" data-autofocus value={code} maxLength={30} invalid={!!err.code} onChange={(e) => setCode(e.target.value.toUpperCase())} placeholder="APD-HELM" /></Field>
          <Field label={t("Group")} htmlFor="si-group" required error={err.group}>
            {newGroup
              ? <div className="row" style={{ gap: 6 }}><TextInput id="si-group" value={group} maxLength={60} invalid={!!err.group} onChange={(e) => setGroup(e.target.value)} placeholder={t("New group name")} /><Button size="sm" onClick={() => { setNewGroup(false); setGroup(groups[0]); }}>{t("Cancel")}</Button></div>
              : <SelectInput id="si-group" value={group} invalid={!!err.group} options={[...groups.map((g) => ({ value: g, label: g })), { value: OTHER, label: t("Other group…") }]}
                  onChange={(e) => { if (e.target.value === OTHER) { setNewGroup(true); setGroup(""); } else setGroup(e.target.value); }} />}
          </Field>
        </div>
        <Field label={t("Name")} htmlFor="si-name" required error={err.name}><TextInput id="si-name" value={name} maxLength={200} invalid={!!err.name} onChange={(e) => setName(e.target.value)} placeholder={t("e.g. White safety helmet")} /></Field>
        <div className="fgrid">
          <Field label={t("Unit")} htmlFor="si-unit" required error={err.unit}><TextInput id="si-unit" value={unit} maxLength={20} invalid={!!err.unit} onChange={(e) => setUnit(e.target.value)} placeholder="pcs, rim, box, pasang" /></Field>
          <Field label={t("Reorder level")} htmlFor="si-min" error={err.minQty} hint={t("Below this, across all locations, the item counts as low and the people who hand out stock are told.")}><TextInput id="si-min" type="number" min={0} step="any" value={min} invalid={!!err.minQty} onChange={(e) => setMin(e.target.value)} /></Field>
        </div>
        <Field label={t("Notes")} htmlFor="si-notes"><textarea id="si-notes" rows={3} maxLength={1000} className="textarea" value={note} onChange={(e) => setNote(e.target.value)} /></Field>
      </form>
    </Overlay>
  );
}

export type MoveMode = "receive" | "issue" | "transfer" | "adjust";
const TITLE: Record<MoveMode, string> = { receive: "Receive stock", issue: "Hand out stock", transfer: "Move stock", adjust: "Correct after a count" };
const HELP: Record<MoveMode, string> = {
  receive: "Stock that arrived: from a supplier, a purchase or another site outside this system.",
  issue: "Stock given to a person (APD to a worker) or used by a department.",
  transfer: "Stock moved between locations, e.g. from the site warehouse to the mess.",
  adjust: "Set a location to what was actually counted. The difference is recorded with your reason.",
};

/** One drawer for the four stock movements. Pass `item` to fix the item (from its page); otherwise the person picks it. */
export function StockMoveDrawer({ open, mode, item, onClose, onDone }: { open: boolean; mode: MoveMode; item: StockItemRow | null; onClose: () => void; onDone: (d: StockItemDetail) => void }) {
  const run = useRun(); const { can } = useAuth(); const canCost = can("assets.view_cost");
  const items = useQuery(() => (open && !item ? get<Paged<StockItemRow>>("/api/stock/items", { pageSize: 200 }) : Promise.resolve(null)), [open, item]);
  const locs = useQuery(() => (open ? get<AssetLocation[]>("/api/locations").catch(() => [] as AssetLocation[]) : Promise.resolve([] as AssetLocation[])), [open]);
  const ccs = useQuery(() => (open && mode === "issue" ? get<AssetCostCenter[]>("/api/cost-centers").catch(() => [] as AssetCostCenter[]) : Promise.resolve([] as AssetCostCenter[])), [open, mode]);
  const [itemId, setItemId] = useState(""); const [loc, setLoc] = useState(""); const [to, setTo] = useState(""); const [qty, setQty] = useState(""); const [price, setPrice] = useState("");
  const [ref, setRef] = useState(""); const [note, setNote] = useState(""); const [cc, setCc] = useState(""); const [who, setWho] = useState<HolderOption | null>(null); const [search, setSearch] = useState("");
  const dq = useDebounced(search, 250);
  const people = useQuery(() => (open && mode === "issue" && dq.trim().length >= 2 ? get<HolderOption[]>("/api/assets/holders", { q: dq.trim() }) : Promise.resolve([] as HolderOption[])), [open, mode, dq]);
  const [err, setErr] = useState<Record<string, string>>({}); const [form, setForm] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setItemId(item?.id ?? ""); setLoc(""); setTo(""); setQty(""); setPrice(""); setRef(""); setNote(""); setCc(""); setWho(null); setSearch(""); setErr({}); setForm(""); } }, [open, item, mode]);
  const chosen = item ?? items.data?.data.find((i) => i.id === itemId) ?? null;
  const active = (locs.data ?? []).filter((l) => !l.archived);
  const locOptions = [{ value: "", label: t("Choose a location…") }, ...active.map((l) => ({ value: l.id, label: `${l.code} · ${l.name}` }))];
  async function submit(e: React.FormEvent) {
    e.preventDefault(); setForm("");
    const n: Record<string, string> = {}; const q = Number(qty.replace(",", "."));
    if (!itemId) n.itemId = t("Choose the item.");
    if (!loc) n.locationId = t("Choose an active location.");
    if (mode === "adjust" ? !(qty.trim() !== "" && q >= 0) : !(q > 0)) n.qty = mode === "adjust" ? t("Enter the quantity counted: 0 or more.") : t("Enter a quantity above 0.");
    if (mode === "issue" && !who && !cc) n.toUserId = t("Say who receives it, or which cost center it is charged to.");
    if (mode === "transfer" && !to) n.toLocationId = t("Choose an active location.");
    if (mode === "adjust" && note.trim().length < 3) n.note = t("Say why (3–500 characters).");
    setErr(n); if (Object.keys(n).length) return;
    const body = mode === "receive" ? { itemId, locationId: loc, qty: q, unitCost: canCost && price.trim() ? Number(price.replace(",", ".")) : null, reference: ref.trim() || null, note: note.trim() || null }
      : mode === "issue" ? { itemId, locationId: loc, qty: q, toUserId: who?.id ?? null, costCenterId: cc || null, note: note.trim() || null }
      : mode === "transfer" ? { itemId, fromLocationId: loc, toLocationId: to, qty: q, note: note.trim() || null }
      : { itemId, locationId: loc, countedQty: q, reason: note.trim() };
    setBusy(true);
    const r = await run(() => post<StockItemDetail>(`/api/stock/${mode}`, body), t("Stock updated."), { silent: true });
    setBusy(false);
    if (r.ok) { onClose(); onDone(r.data); return; }
    const fe = r.fields ?? {};
    setErr({ itemId: fe.itemId ?? "", locationId: fe.locationId ?? fe.fromLocationId ?? "", toLocationId: fe.toLocationId ?? "", qty: fe.qty ?? fe.countedQty ?? "", toUserId: fe.toUserId ?? "", costCenterId: fe.costCenterId ?? "", note: fe.note ?? fe.reason ?? "", unitCost: fe.unitCost ?? "" });
    if (!Object.values(fe).some(Boolean)) setForm(r.error);
  }
  return (
    <Overlay open={open} onClose={onClose} side="right" title={t(TITLE[mode])} description={chosen ? `${chosen.code} · ${chosen.name}` : t(HELP[mode])}
      footer={<><Button onClick={onClose}>{t("Cancel")}</Button><Button variant="primary" type="submit" form="stock-move-form" disabled={busy}>{busy ? t("Saving…") : t("Save")}</Button></>}>
      <form id="stock-move-form" className="stack" noValidate onSubmit={submit}>
        {form && <div className="form-alert err" role="alert">{form}</div>}
        {chosen && <p className="field-help">{t(HELP[mode])} {t("On hand: {n}.", { n: qtyText(chosen.onHand, chosen.unit) })}</p>}
        {!item && (
          <Field label={t("Item")} htmlFor="sm-item" required error={err.itemId}>
            <SelectInput id="sm-item" data-autofocus value={itemId} invalid={!!err.itemId} onChange={(e) => setItemId(e.target.value)}
              options={[{ value: "", label: t("Choose an item…") }, ...(items.data?.data ?? []).map((i) => ({ value: i.id, label: `${i.code} · ${i.name} (${qtyText(i.onHand, i.unit)})` }))]} />
          </Field>
        )}
        <Field label={mode === "transfer" ? t("From") : t("Location")} htmlFor="sm-loc" required error={err.locationId}><SelectInput id="sm-loc" value={loc} invalid={!!err.locationId} options={locOptions} onChange={(e) => setLoc(e.target.value)} /></Field>
        {mode === "transfer" && <Field label={t("To")} htmlFor="sm-to" required error={err.toLocationId}><SelectInput id="sm-to" value={to} invalid={!!err.toLocationId} options={locOptions.filter((o) => o.value !== loc)} onChange={(e) => setTo(e.target.value)} /></Field>}
        <div className="fgrid">
          <Field label={mode === "adjust" ? t("Quantity counted") : t("Quantity")} htmlFor="sm-qty" required error={err.qty}>
            <TextInput id="sm-qty" inputMode="decimal" autoComplete="off" value={qty} invalid={!!err.qty} onChange={(e) => setQty(e.target.value)} placeholder={chosen?.unit} />
          </Field>
          {mode === "receive" && canCost && <Field label={t("Price per unit (optional)")} htmlFor="sm-price" error={err.unitCost} hint={t("Updates the average cost.")}><TextInput id="sm-price" inputMode="decimal" value={price} invalid={!!err.unitCost} onChange={(e) => setPrice(e.target.value)} /></Field>}
          {mode === "receive" && <Field label={t("Delivery note or PO")} htmlFor="sm-ref"><TextInput id="sm-ref" value={ref} maxLength={80} onChange={(e) => setRef(e.target.value)} /></Field>}
        </div>
        {mode === "issue" && (
          <>
            <Field label={t("Given to (person)")} htmlFor="sm-who" error={err.toUserId}>
              {who
                ? <div className="row" style={{ gap: 8 }}><b>{who.name}</b><small className="muted">{who.email}</small><Button size="sm" onClick={() => setWho(null)}>{t("Change")}</Button></div>
                : <>
                    <TextInput id="sm-who" value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t("Type at least 2 letters of a name…")} invalid={!!err.toUserId} />
                    {(people.data ?? []).length > 0 && <ul className="mini-list">{people.data!.slice(0, 8).map((p) => <li key={p.id}><div><strong>{p.name}</strong><small>{p.email}{p.department ? ` · ${p.department}` : ""}</small></div><Button size="sm" onClick={() => setWho(p)}>{t("Choose")}</Button></li>)}</ul>}
                  </>}
            </Field>
            <Field label={t("Charged to (cost center)")} htmlFor="sm-cc" error={err.costCenterId}>
              <SelectInput id="sm-cc" value={cc} options={[{ value: "", label: t("— None —") }, ...(ccs.data ?? []).filter((c) => !c.archived).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))]} onChange={(e) => setCc(e.target.value)} />
            </Field>
          </>
        )}
        <Field label={mode === "adjust" ? t("Reason") : t("Note (optional)")} htmlFor="sm-note" required={mode === "adjust"} error={err.note}>
          <TextInput id="sm-note" value={note} maxLength={500} invalid={!!err.note} onChange={(e) => setNote(e.target.value)} placeholder={mode === "adjust" ? t("e.g. Monthly count at the mess, 1 damaged") : undefined} />
        </Field>
      </form>
    </Overlay>
  );
}
