"use client";

import { useRef, useState } from "react";
import { FileText, Star, Trash2, Upload } from "lucide-react";
import { Panel } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Field, TextInput } from "@/components/ui/field";
import { ConfirmOverlay, type ConfirmSpec } from "@/components/ui/confirm";
import { ErrorState, SkeletonRows } from "@/components/ui/states";
import { api, get, post } from "@/lib/api/client";
import type { AssetDetail, AssetFile } from "@/lib/api/types";
import { useAuth } from "@/lib/auth";
import { useQuery } from "@/lib/hooks";
import { fmtDate } from "@/lib/format";
import { useRun } from "@/lib/use-run";
import { t } from "@/i18n";

const MAX_PHOTO = 5 * 1024 * 1024, MAX_DOC = 10 * 1024 * 1024;
const kb = (n: number) => (n >= 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`);

/** AST-006 — photos and documents of one asset. The server checks what the bytes really are; this only saves a round trip for obvious mistakes. */
export function FilesPanel({ asset, onChanged }: { asset: AssetDetail; onChanged: () => void }) {
  const { can } = useAuth(); const run = useRun(); const edit = can("assets.update") && !asset.archived;
  const q = useQuery(() => get<AssetFile[]>(`/api/assets/${asset.id}/files`), [asset.id]);
  const input = useRef<HTMLInputElement>(null); const [desc, setDesc] = useState(""); const [err, setErr] = useState(""); const [busy, setBusy] = useState(false); const [confirm, setConfirm] = useState<ConfirmSpec | null>(null);
  if (q.error) return <ErrorState message={q.error.message} onRetry={q.reload} />;
  if (!q.data) return <SkeletonRows rows={3} />;
  const photos = q.data.filter((f) => f.kind === "Photo"); const docs = q.data.filter((f) => f.kind === "Document");

  async function pick(e: React.ChangeEvent<HTMLInputElement>) {
    const f = e.target.files?.[0]; e.target.value = ""; setErr("");
    if (!f) return;
    const photo = /\.(png|jpe?g|webp)$/i.test(f.name);
    if (f.size > (photo ? MAX_PHOTO : MAX_DOC)) { setErr(t("The file is too large ({max} MB at most).", { max: (photo ? MAX_PHOTO : MAX_DOC) / 1024 / 1024 })); return; }
    setBusy(true);
    const r = await run(() => api<AssetFile>(`/api/assets/${asset.id}/files`, { method: "POST", rawBody: f, contentType: f.type || "application/octet-stream", query: { name: f.name, description: desc.trim() || undefined } }), t("File added."), { silent: true });
    setBusy(false);
    if (!r.ok) { setErr(t(r.fields?.file ?? r.fields?.name ?? r.error)); return; }
    setDesc(""); q.reload(); onChanged();
  }
  const remove = (f: AssetFile) => setConfirm({
    title: t("Remove {name}?", { name: f.fileName }), danger: true, confirmLabel: t("Remove"), body: <>{t("The file is deleted. The asset's history notes that it was removed.")}</>,
    onConfirm: async () => { if ((await run(() => api(`/api/files/${f.id}`, { method: "DELETE" }), t("File removed."))).ok) { q.reload(); onChanged(); } },
  });
  const cover = async (f: AssetFile) => { if ((await run(() => post(`/api/files/${f.id}/cover`), t("Cover photo changed."))).ok) { q.reload(); onChanged(); } };

  return (
    <div className="stack">
      {edit && (
        <Panel title={t("Add a file")} description={t("Photos (PNG, JPEG, WebP, up to 5 MB) and documents (PDF, DOCX, XLSX, up to 10 MB).")}>
          <div className="fgrid">
            <Field label={t("Description (optional)")} htmlFor="fl-desc"><TextInput id="fl-desc" value={desc} maxLength={200} onChange={(e) => setDesc(e.target.value)} /></Field>
            <div style={{ alignSelf: "end" }}>
              <input ref={input} id="fl-input" type="file" accept=".png,.jpg,.jpeg,.webp,.pdf,.docx,.xlsx" onChange={pick} style={{ display: "none" }} aria-label={t("Choose a file")} />
              <Button variant="primary" disabled={busy} onClick={() => input.current?.click()}><Upload size={15} /> {busy ? t("Uploading…") : t("Choose a file")}</Button>
            </div>
          </div>
          {err && <div className="form-alert err" role="alert" style={{ marginTop: 8 }}>{err}</div>}
        </Panel>
      )}
      <Panel title={t("Photos")}>
        {photos.length === 0 ? <p className="field-help">{t("No photos yet.")}</p> : (
          <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fill,minmax(150px,1fr))", gap: 12 }}>
            {photos.map((f) => (
              <figure key={f.id} style={{ margin: 0 }}>
                <a href={`/api/files/${f.id}`} target="_blank" rel="noreferrer">{/* eslint-disable-next-line @next/next/no-img-element */}<img src={`/api/files/${f.id}`} alt={f.description ?? f.fileName} style={{ width: "100%", height: 120, objectFit: "cover", borderRadius: 8 }} /></a>
                <figcaption style={{ fontSize: 12 }}>
                  {f.isPrimary && <b>★ {t("Cover")} </b>}{f.description ?? f.fileName}
                  {edit && <span className="row" style={{ gap: 4, marginTop: 4 }}>
                    {!f.isPrimary && <Button size="sm" aria-label={t("Make {name} the cover", { name: f.fileName })} onClick={() => void cover(f)}><Star size={13} /></Button>}
                    <Button size="sm" variant="danger-outline" aria-label={t("Remove {name}", { name: f.fileName })} onClick={() => remove(f)}><Trash2 size={13} /></Button>
                  </span>}
                </figcaption>
              </figure>
            ))}
          </div>
        )}
      </Panel>
      <Panel title={t("Documents")}>
        {docs.length === 0 ? <p className="field-help">{t("No documents yet.")}</p> : (
          <table className="tbl" aria-label={t("Documents")}>
            <thead><tr><th>{t("File")}</th><th className="hide-sm">{t("Description")}</th><th className="hide-md">{t("Added")}</th><th /></tr></thead>
            <tbody>{docs.map((f) => (
              <tr key={f.id}>
                <td><a href={`/api/files/${f.id}`} download={f.fileName}><FileText size={14} style={{ verticalAlign: -2 }} /> {f.fileName}</a><small className="sub">{kb(f.size)}</small></td>
                <td className="hide-sm">{f.description ?? "—"}</td><td className="hide-md">{fmtDate(f.uploadedAt)}{f.uploadedByName ? ` · ${f.uploadedByName}` : ""}</td>
                <td>{edit && <Button size="sm" variant="danger-outline" aria-label={t("Remove {name}", { name: f.fileName })} onClick={() => remove(f)}><Trash2 size={13} /></Button>}</td>
              </tr>))}</tbody>
          </table>
        )}
      </Panel>
      <ConfirmOverlay spec={confirm} onClose={() => setConfirm(null)} />
    </div>
  );
}
