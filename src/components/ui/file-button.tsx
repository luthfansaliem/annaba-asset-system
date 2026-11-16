"use client";

import { useId, useState } from "react";
import { Upload } from "lucide-react";
import { t } from "@/i18n";

/** A file picker styled like the other buttons (the browser's own "Choose File" control is not themeable), with the chosen file's name beside it. */
export function FileButton({ id, accept, onChange, ariaLabel, ref }: {
  id?: string; accept?: string; onChange: (e: React.ChangeEvent<HTMLInputElement>) => void; ariaLabel?: string; ref?: React.Ref<HTMLInputElement>;
}) {
  const auto = useId(); const fid = id ?? auto; const [name, setName] = useState("");
  return (
    <span className="file-pick">
      <input ref={ref} id={fid} type="file" accept={accept} className="sr-only" aria-label={ariaLabel}
        onChange={(e) => { setName(e.target.files?.[0]?.name ?? ""); onChange(e); }} />
      <label htmlFor={fid} className="btn sm"><Upload size={14} /> {t("Choose file")}</label>
      <span className="muted">{name || t("No file chosen")}</span>
    </span>
  );
}
