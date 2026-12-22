import type { InputHTMLAttributes } from "react";
import { useI18n } from "./i18n";

// A field named inside itself (`field-float`): the screens before sign-in, and a new
// station's name.
export function FloatingField({ label, ...input }: { label: string } & InputHTMLAttributes<HTMLInputElement>) {
  return (
    <label className="field-float">
      <input {...input} placeholder=" " />
      <span>{label}</span>
    </label>
  );
}

// The name of an account, where somebody says who they are.
export function NameField({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const { t } = useI18n();
  return <FloatingField label={t("access.name")} value={value} onChange={(e) => onChange(e.target.value)} autoComplete="username" autoFocus required />;
}

// An account's existing password, typed once: a new one is asked for twice
// (PasswordPair).
export function PasswordField({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const { t } = useI18n();
  return (
    <FloatingField
      label={t("access.password")}
      type="password"
      value={value}
      onChange={(e) => onChange(e.target.value)}
      autoComplete="current-password"
      required
    />
  );
}
