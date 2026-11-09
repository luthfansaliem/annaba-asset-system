/**
 * Stocktake scans taken while the network is down (PRD STK-006 "offline").
 *
 * The page stays open in the browser; when a scan can't reach the server it is kept here and replayed in order once the connection is back.
 * Only the tag, the result, a location id and a note are stored (no names, no costs), under a key that includes the signed-in user, so a
 * shared device never replays one person's scans as another. The server decides what is valid: a scan it refuses is kept in the "refused"
 * list with its reason instead of being retried forever.
 */
export type QueuedScan = { id: string; tag: string; result: "Found" | "Damaged"; locationId: string | null; note: string | null; at: string };
export type RefusedScan = { scan: QueuedScan; reason: string };
export type QueueState = { waiting: QueuedScan[]; refused: RefusedScan[] };

const KEY = (userId: string, stocktakeId: string) => `annaba-asset:stocktake-queue:${userId}:${stocktakeId}`;

export function loadQueue(userId: string, stocktakeId: string, storage: Pick<Storage, "getItem"> = localStorage): QueueState {
  try {
    const raw = storage.getItem(KEY(userId, stocktakeId)); if (!raw) return { waiting: [], refused: [] };
    const v = JSON.parse(raw) as Partial<QueueState>;
    return { waiting: Array.isArray(v.waiting) ? v.waiting : [], refused: Array.isArray(v.refused) ? v.refused : [] };
  } catch { return { waiting: [], refused: [] }; }
}

export function saveQueue(userId: string, stocktakeId: string, state: QueueState, storage: Pick<Storage, "setItem" | "removeItem"> = localStorage) {
  try {
    if (state.waiting.length === 0 && state.refused.length === 0) storage.removeItem(KEY(userId, stocktakeId));
    else storage.setItem(KEY(userId, stocktakeId), JSON.stringify(state));
  } catch { /* storage full or blocked: the scan stays on screen only */ }
}

/** True for "the request never got an answer": no connection, DNS failure, or a gateway that has lost the API. */
export function isNetworkFailure(e: unknown, online = typeof navigator === "undefined" ? true : navigator.onLine): boolean {
  if (!online) return true;
  if (e instanceof TypeError) return true;
  const status = (e as { status?: number } | null)?.status;
  return status === 502 || status === 503 || status === 504;
}

export function newScan(input: Omit<QueuedScan, "id" | "at">, now = new Date()): QueuedScan {
  const id = typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${now.getTime()}-${Math.random().toString(36).slice(2)}`;
  return { ...input, id, at: now.toISOString() };
}

export type Sender = (scan: QueuedScan) => Promise<void>;

/**
 * Replays the waiting scans in the order they were taken. A scan that goes through is dropped from the queue; one the server refuses (a validation
 * or conflict answer) moves to "refused" with the server's reason; a network failure stops the run and keeps everything that is left.
 */
export async function replay(state: QueueState, send: Sender, onProgress?: (s: QueueState) => void): Promise<{ state: QueueState; sent: number; stoppedOffline: boolean }> {
  let waiting = [...state.waiting]; const refused = [...state.refused]; let sent = 0;
  while (waiting.length > 0) {
    const next = waiting[0];
    try { await send(next); sent++; waiting = waiting.slice(1); }
    catch (e) {
      if (isNetworkFailure(e)) { const s = { waiting, refused }; onProgress?.(s); return { state: s, sent, stoppedOffline: true }; }
      const f = e as { message?: string; fields?: Record<string, string> };
      refused.push({ scan: next, reason: f.fields?.tag ?? f.fields?.note ?? f.message ?? "Refused by the server." }); waiting = waiting.slice(1);
    }
    onProgress?.({ waiting, refused });
  }
  return { state: { waiting, refused }, sent, stoppedOffline: false };
}
