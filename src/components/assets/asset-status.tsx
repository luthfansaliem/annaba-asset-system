import { Badge, type BadgeTone } from "@/components/ui/badge";
import { t } from "@/i18n";

const MAP: Record<string, [BadgeTone, string]> = {
  InStock: ["blue", "In stock"], InUse: ["green", "In use"], InMaintenance: ["orange", "In maintenance"], Retired: ["gray", "Retired"],
  Requested: ["gray", "Requested"], Approved: ["gray", "Approved"], Ordered: ["gray", "Ordered"], Received: ["blue", "Received"],
  PendingDisposal: ["orange", "Pending disposal"], Disposed: ["gray", "Disposed"], Lost: ["red", "Lost"], Stolen: ["red", "Stolen"], WrittenOff: ["gray", "Written off"],
};

/** Readable, translated name of a status value (e.g. PendingDisposal → Pending disposal). */
export const statusLabel = (status: string) => t((MAP[status] ?? ["gray", status])[1]);

export const STATUS_OPTIONS = [{ value: "InStock", label: "In stock" }, { value: "InUse", label: "In use" }];

export function AssetStatusBadge({ status, archived }: { status: string; archived?: boolean }) {
  if (archived) return <Badge tone="gray">{t("Archived")}</Badge>;
  const [tone, label] = MAP[status] ?? ["gray", status];
  return <Badge tone={tone}>{t(label)}</Badge>;
}
