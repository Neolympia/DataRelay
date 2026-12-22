import type { ReactNode } from "react";
import { useI18n } from "../i18n";
import { field } from "../ui";
import { numberField } from "./edit";

export function Timeout({ value, onChange }: { value: number | undefined; onChange: (value: number | undefined) => void }) {
  const { t } = useI18n();
  return (
    <Labelled label={t("prog.form.timeout")}>
      <input type="number" className={`${field} w-32`} value={value ?? ""} onChange={(event) => onChange(numberField(event.target.value))} />
    </Labelled>
  );
}

export function Labelled({ label, children }: { label: string; children: ReactNode }) {
  return (
    <label className="flex min-w-48 flex-col gap-1 text-small">
      <span className="text-label text-text-muted">{label}</span>
      {children}
    </label>
  );
}
