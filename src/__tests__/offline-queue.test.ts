import { describe, expect, it } from "vitest";
import { isNetworkFailure, loadQueue, newScan, replay, saveQueue, type QueueState } from "@/lib/offline-queue";

const mem = () => { const m = new Map<string, string>(); return { getItem: (k: string) => m.get(k) ?? null, setItem: (k: string, v: string) => void m.set(k, v), removeItem: (k: string) => void m.delete(k), m }; };
const scan = (tag: string) => newScan({ tag, result: "Found", locationId: null, note: null });

describe("offline stocktake queue", () => {
  it("keeps scans per user and per count, and forgets an empty queue", () => {
    const s = mem(); const q: QueueState = { waiting: [scan("A-1")], refused: [] };
    saveQueue("u1", "c1", q, s);
    expect(loadQueue("u1", "c1", s).waiting.map((x) => x.tag)).toEqual(["A-1"]);
    expect(loadQueue("u2", "c1", s).waiting).toEqual([]);   // another person on the same device sees nothing
    expect(loadQueue("u1", "c2", s).waiting).toEqual([]);
    saveQueue("u1", "c1", { waiting: [], refused: [] }, s);
    expect(s.m.size).toBe(0);
  });

  it("survives corrupt storage", () => {
    const s = mem(); s.setItem("annaba-asset:stocktake-queue:u1:c1", "{not json");
    expect(loadQueue("u1", "c1", s)).toEqual({ waiting: [], refused: [] });
  });

  it("tells a dropped connection from an answer", () => {
    expect(isNetworkFailure(new TypeError("Failed to fetch"), true)).toBe(true);
    expect(isNetworkFailure({ status: 503 }, true)).toBe(true);
    expect(isNetworkFailure({ status: 422 }, true)).toBe(false);
    expect(isNetworkFailure({ status: 409 }, true)).toBe(false);
    expect(isNetworkFailure(new Error("anything"), false)).toBe(true);   // the browser says it is offline
  });

  it("replays in order, drops what went through and keeps refused scans with the reason", async () => {
    const order: string[] = [];
    const r = await replay({ waiting: [scan("A"), scan("B"), scan("C")], refused: [] }, async (s) => { order.push(s.tag); if (s.tag === "B") throw Object.assign(new Error("nope"), { status: 422, fields: { tag: "B isn't in the sample" } }); });
    expect(order).toEqual(["A", "B", "C"]); expect(r.sent).toBe(2); expect(r.stoppedOffline).toBe(false);
    expect(r.state.waiting).toEqual([]); expect(r.state.refused).toHaveLength(1); expect(r.state.refused[0].reason).toBe("B isn't in the sample");
  });

  it("stops at the first network failure and keeps the rest, in order", async () => {
    let calls = 0;
    const r = await replay({ waiting: [scan("A"), scan("B"), scan("C")], refused: [] }, async () => { calls++; if (calls === 2) throw new TypeError("Failed to fetch"); });
    expect(r.sent).toBe(1); expect(r.stoppedOffline).toBe(true); expect(r.state.waiting.map((x) => x.tag)).toEqual(["B", "C"]);
  });
});
