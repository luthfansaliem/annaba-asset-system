"use client";

import { useEffect, useRef, useState } from "react";
import { Camera, X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { t } from "@/i18n";

type Detector = { detect: (src: CanvasImageSource) => Promise<{ rawValue: string }[]> };
type DetectorCtor = new (o: { formats: string[] }) => Detector;

/** True when the browser can read QR codes from the camera (BarcodeDetector). Otherwise people type or use a USB scanner, which works everywhere. */
export const cameraScanSupported = () => typeof window !== "undefined" && "BarcodeDetector" in window && !!navigator.mediaDevices?.getUserMedia;

/** AST-011 — scan a label with the device camera. Calls `onScan` once per distinct code (and ignores the same code for 3 seconds so one label isn't counted twice). */
export function QrScanner({ onScan }: { onScan: (value: string) => void }) {
  const [on, setOn] = useState(false); const [err, setErr] = useState("");
  const video = useRef<HTMLVideoElement>(null); const cb = useRef(onScan); cb.current = onScan;
  useEffect(() => {
    if (!on) return;
    let stop = false; let stream: MediaStream | null = null; let timer = 0; const last = { v: "", at: 0 };
    (async () => {
      try {
        const Ctor = (window as unknown as { BarcodeDetector: DetectorCtor }).BarcodeDetector; const det = new Ctor({ formats: ["qr_code"] });
        stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment" } });
        if (stop || !video.current) return;
        video.current.srcObject = stream; await video.current.play();
        const tick = async () => {
          if (stop || !video.current) return;
          try {
            const codes = await det.detect(video.current);
            const v = codes[0]?.rawValue;
            if (v && (v !== last.v || Date.now() - last.at > 3000)) { last.v = v; last.at = Date.now(); cb.current(v); }
          } catch { /* a frame that can't be read is simply skipped */ }
          timer = window.setTimeout(tick, 250);
        };
        void tick();
      } catch { setErr(t("The camera could not be opened. Type the tag instead.")); setOn(false); }
    })();
    return () => { stop = true; window.clearTimeout(timer); stream?.getTracks().forEach((x) => x.stop()); };
  }, [on]);
  if (!cameraScanSupported()) return null;
  return (
    <div className="stack" style={{ gap: 8 }}>
      {!on ? <Button type="button" onClick={() => { setErr(""); setOn(true); }}><Camera size={16} /> {t("Scan with camera")}</Button>
        : <><video ref={video} muted playsInline aria-label={t("Camera view")} style={{ width: "100%", maxWidth: 360, borderRadius: 8, background: "#000" }} />
          <div><Button type="button" onClick={() => setOn(false)}><X size={16} /> {t("Stop camera")}</Button></div></>}
      {err && <p className="field-error" role="alert">{err}</p>}
    </div>
  );
}
