"use client";

import { useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { get } from "@/lib/api/client";
import type { AssetDetail } from "@/lib/api/types";

/** Target of the QR code on an asset label: `/a/{tag}` is stable even if the internal id ever changes. Opens the asset, or says it can't be found. */
export default function AssetByTag() {
  const { tag } = useParams<{ tag: string }>(); const router = useRouter(); const [err, setErr] = useState<string | null>(null);
  useEffect(() => {
    get<AssetDetail>(`/api/assets/by-tag/${encodeURIComponent(tag)}`).then((a) => router.replace(`/assets/${a.id}`), (e: Error) => setErr(e.message));
  }, [tag, router]);
  return err ? <ErrorState message={err} /> : <SkeletonRows rows={3} />;
}
