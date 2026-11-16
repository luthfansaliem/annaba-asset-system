"use client";

import { Fragment, useEffect, useState } from "react";
import { initLang, savedLang, setLang, useLang } from "./index";
import { useAuth } from "@/lib/auth";

/**
 * Applies the language saved on this device on first load (else the deployment default from /api/settings/public, Indonesian when unknown), follows the signed-in person's own language setting, and re-creates the page tree when the language
 * changes so every string (including ones computed outside React) is rendered again in the new language.
 */
export function LangBoundary({ children }: { children: React.ReactNode }) {
  const lang = useLang(); const { user } = useAuth();
  // nothing is shown until the language is known, so a page never flashes in one language and re-mounts in the other (and loses what was typed)
  const [ready, setReady] = useState(false);
  useEffect(() => {
    if (savedLang()) { initLang(); setReady(true); return; }
    let live = true; const ctl = new AbortController(); const timer = setTimeout(() => ctl.abort(), 1500);
    fetch("/api/settings/public", { cache: "no-store", credentials: "same-origin", signal: ctl.signal })
      .then((r) => (r.ok ? r.json() : null)).catch(() => null)
      .then((s: { defaultLanguage?: string } | null) => { clearTimeout(timer); if (!live) return; initLang(s?.defaultLanguage === "en" ? "en" : "id"); setReady(true); });
    return () => { live = false; clearTimeout(timer); ctl.abort(); };
  }, []);
  useEffect(() => { if (user?.language) setLang(user.language); }, [user?.language]);
  return ready ? <Fragment key={lang}>{children}</Fragment> : null;
}
