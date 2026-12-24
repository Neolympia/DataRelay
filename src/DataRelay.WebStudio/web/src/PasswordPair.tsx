import { useId, type InputHTMLAttributes, type ReactNode } from "react";
import { useI18n } from "./i18n";
import { FloatingField } from "./SignInFields";
import { field, fieldLabel } from "./ui";

export type Pair = { password: string; repeat: string };

export const emptyPair: Pair = { password: "", repeat: "" };

// Both typed, and the same: a password set with a typo locks its owner out.
export function pairReady(pair: Pair): boolean {
  return pair.password !== "" && pair.password === pair.repeat;
}

// One thing asked of the password, and whether what is typed so far meets it.
type PasswordRule = { text: string; met: boolean };

type Props = {
  value: Pair;
  onChange: (pair: Pair) => void;
  rules: readonly PasswordRule[];
  // The first field's name, "Password" unless it is a new one beside a current one.
  label?: string;
  // Named inside each field, as on the screens before sign-in.
  floating?: boolean;
};

// Every new password of the studio, an account's (AccountPassword) or a file's
// (CopyExportForm): typed twice, saying so as soon as the two differ, with what is asked of
// it listed before typing and ticked off as it is met. The rules are said to a screen reader
// with the first field, and stand in one run of short items, so they do not push the button
// off the screen.
export function PasswordPair({ value, onChange, rules, label, floating = false }: Props) {
  const { t } = useI18n();
  const rulesId = useId();
  const differ = value.repeat !== "" && value.password !== value.repeat;
  const Field = floating ? FloatingField : NamedField;

  return (
    <div className="space-y-4">
      <Field
        label={label ?? t("access.password")}
        type="password"
        autoComplete="new-password"
        value={value.password}
        onChange={(e) => onChange({ ...value, password: e.target.value })}
        aria-describedby={rulesId}
      />
      <Field
        label={t("access.repeatPassword")}
        className={differ ? "border-hot" : ""}
        type="password"
        autoComplete="new-password"
        value={value.repeat}
        onChange={(e) => onChange({ ...value, repeat: e.target.value })}
        aria-invalid={differ}
      />
      {differ && <p className="text-label text-hot">{t("access.passwordsDiffer")}</p>}
      <ul id={rulesId} className="flex flex-wrap gap-x-4 gap-y-1 text-label" aria-label={t("copyPassword.rules")}>
        {rules.map(({ text, met }) => (
          <li key={text} className={met ? "text-acid" : "text-text-muted"}>
            {met ? "✓" : "✗"} {text}
          </li>
        ))}
      </ul>
    </div>
  );
}

// Named above, never by its placeholder, which goes once something is typed.
function NamedField({ label, className, ...input }: { label: ReactNode } & InputHTMLAttributes<HTMLInputElement>) {
  return (
    <label className={fieldLabel}>
      <span>{label}</span>
      <input {...input} className={`${field} ${className ?? ""}`} />
    </label>
  );
}
