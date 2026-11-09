"use client";

import { useParams } from "next/navigation";
import Link from "next/link";
import { ArrowLeft, Printer } from "lucide-react";
import { PageHeader } from "@/components/page-header";
import { Button } from "@/components/ui/button";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get, post } from "@/lib/api/client";
import type { HandoverReceipt } from "@/lib/api/types";
import { useQuery } from "@/lib/hooks";
import { fmtDate, fmtDateTime } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

/** CUS-005 — the handover receipt (berita acara serah terima). Print it, sign it, file it; the receiver can also confirm it here. */
export default function ReceiptPage() {
  const { id } = useParams<{ id: string }>(); const run = useRun();
  const q = useQuery(() => get<HandoverReceipt>(`/api/assignments/${id}/receipt`), [id]);
  if (q.error) return <ErrorState message={q.error.message} onRetry={q.reload} />;
  if (!q.data) return <SkeletonRows rows={6} />;
  const r = q.data;
  const confirm = async () => { if ((await run(() => post(`/api/assignments/${r.id}/acknowledge`), t("Thank you. Receipt confirmed."))).ok) q.reload(); };
  const rows: [string, React.ReactNode][] = [
    [t("Asset tag"), r.assetTag], [t("Asset"), r.assetName], [t("Category"), r.categoryName], [t("Model"), r.modelName], [t("Serial number"), r.serialNo], [t("Location"), r.locationName],
    [t("Condition"), t(r.condition)], [t("Return by"), r.dueDate ? fmtDate(r.dueDate) : null], [t("Note"), r.note],
  ];
  return (
    <>
      <div className="no-print">
        <p><Link href="/my-assets" className="link-btn"><ArrowLeft size={14} /> {t("Back")}</Link></p>
        <PageHeader title={t("Handover receipt")} description={r.receiptNo ?? ""}
          actions={<div className="row" style={{ gap: 8 }}>
            {r.canAcknowledge && <Button variant="primary" onClick={confirm}>{t("Confirm receipt")}</Button>}
            <Button onClick={() => window.print()}><Printer size={16} /> {t("Print")}</Button>
          </div>} />
      </div>
      <article className="receipt" aria-label={t("Handover receipt")}>
        <h2>{t("Handover receipt")}</h2>
        <p className="receipt-no">{r.receiptNo ?? ""} · {fmtDateTime(r.assignedAt)}</p>
        <p>{r.kind === "Transfer"
          ? t("{from} passed the asset below to {to}.", { from: r.fromName ?? "—", to: r.toName })
          : t("{giver} handed the asset below to {to}.", { giver: r.givenByName ?? "—", to: r.toName })}</p>
        <div className="kv wide">{rows.map(([k, v]) => <span key={k} style={{ display: "contents" }}><span>{k}</span><b>{v ?? "—"}</b></span>)}</div>
        <p>{t("The receiver confirms the asset was received in the condition shown above and will look after it until it is returned.")}</p>
        {r.acknowledgedAt && <p className="receipt-ok">{t("Confirmed by {name} on {date}.", { name: r.toName, date: fmtDateTime(r.acknowledgedAt) })}</p>}
        <div className="receipt-sign">
          <div><span>{r.kind === "Transfer" ? t("Handed over by") : t("Given by")}</span><i /><b>{(r.kind === "Transfer" ? r.fromName : r.givenByName) ?? ""}</b></div>
          <div><span>{t("Received by")}</span><i /><b>{r.toName}{r.toDepartment ? ` · ${r.toDepartment}` : ""}</b></div>
        </div>
      </article>
    </>
  );
}
