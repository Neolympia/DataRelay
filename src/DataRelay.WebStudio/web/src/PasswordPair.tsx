import { useI18n } from "./i18n";
import { FloatingField } from "./SignInFields";
import { field, fieldLabel } from "./ui";

export type Pair = { password: string; repeat: string };

export const emptyPair: Pair = { password: "", repeat: "" };

// Both typed, and the same: a password set with a typo locks its owner out.
export function pairReady(pair: Pair): boolean {
  return pair.password !== "" && pair.password === pair.repeat;
}

type Props = {
  value: Pair;
  onChange: (pair: Pair) => void;
  // The first field's name, "Password" unless it is a new one beside a current one.
  label?: string;
  // What the new password has to meet, said with its first field.
  describedBy?: string;
  // Named inside each field, as on the screens before sign-in.
  floating?: boolean;
};

// A new password typed twice, saying so as soon as the two differ. Each field is
// named above it, never by its placeholder, which goes once something is typed.
export function PasswordPair({ value, onChange, label, describedBy, floating = false }: Props) {
  const { t } = useI18n();
  const differ = value.repeat !== "" && value.password !== value.repeat;

  if (floating) {
    return (
      <div className="space-y-3.5">
        <FloatingField
          label={label ?? t("access.password")}
          type="password"
          autoComplete="new-password"
          value={value.password}
          onChange={(e) => onChange({ ...value, password: e.target.value })}
          aria-describedby={describedBy}
        />
        <FloatingField
          label={t("access.repeatPassword")}
          className={differ ? "border-hot" : undefined}
          type="password"
          autoComplete="new-password"
          value={value.repeat}
          onChange={(e) => onChange({ ...value, repeat: e.target.value })}
          aria-invalid={differ}
        />
        {differ && <p className="text-label text-hot">{t("access.passwordsDiffer")}</p>}
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <label className={fieldLabel}>
        <span>{label ?? t("access.password")}</span>
        <input
          className={field}
          type="password"
          autoComplete="new-password"
          value={value.password}
          onChange={(e) => onChange({ ...value, password: e.target.value })}
          aria-describedby={describedBy}
        />
      </label>
      <label className={fieldLabel}>
        <span>{t("access.repeatPassword")}</span>
        <input
          className={`${field} ${differ ? "border-hot" : ""}`}
          type="password"
          autoComplete="new-password"
          value={value.repeat}
          onChange={(e) => onChange({ ...value, repeat: e.target.value })}
          aria-invalid={differ}
        />
      </label>
      {differ && <p className="text-label text-hot">{t("access.passwordsDiffer")}</p>}
    </div>
  );
}
