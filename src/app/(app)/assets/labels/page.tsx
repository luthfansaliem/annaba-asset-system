"use client";

import { Suspense, useEffect, useState } from "react";
import { useSearchParams } from "next/navigation";
import { Printer } from "lucide-react";
import QRCode from "qrcode";
import { PageHeader } from "@/components/page-header";
import { Button } from "@/components/ui/button";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { Require } from "@/components/page-guard";
import { get } from "@/lib/api/client";
import type { AssetDetail } from "@/lib/api/types";
import { t } from "@/i18n";

type Label = { tag: string; name: string; category: string; qr: string };
const MAX = 100;

/** AST-010 — printable QR labels. The QR holds `{origin}/a/{tag}`; scanning it with a phone opens the asset once signed in. */
function Labels() {
  const ids = (useSearchParams().get("ids") ?? "").split(",").filter(Boolean).slice(0, MAX);
  const [labels, setLabels] = useState<Label[] | null>(null); const [err, setErr] = useState<string | null>(null);
  useEffect(() => {
    let live = true;
    Promise.all(ids.map((id) => get<AssetDetail>(`/api/assets/${id}`))).then(async (list) => {
      const out = await Promise.all(list.map(async (a) => ({ tag: a.tag, name: a.name, category: a.categoryName, qr: await QRCode.toDataURL(`${window.location.origin}/a/${encodeURIComponent(a.tag)}`, { margin: 1, width: 240, errorCorrectionLevel: "M" }) })));
      if (live) setLabels(out);
    }, (e: Error) => live && setErr(e.message));
    return () => { live = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ids.join(",")]);
  return (
    <Require perm="assets.read">
      <div className="no-print"><PageHeader title={t("Asset labels")} description={t("Print and stick one on each asset. Scanning the code opens the asset.")}
        actions={<Button variant="primary" disabled={!labels?.length} onClick={() => window.print()}><Printer size={16} /> {t("Print")}</Button>} /></div>
      {err ? <ErrorState message={err} /> : !labels ? <SkeletonRows rows={3} /> : labels.length === 0 ? <p>{t("No assets selected.")}</p> : (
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
