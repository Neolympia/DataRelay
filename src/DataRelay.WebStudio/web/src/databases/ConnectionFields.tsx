import { useId, type ReactNode } from "react";
import { useI18n } from "../i18n";
import { pieceText } from "../pieceLabel";
import { caption, choice, field, fieldLabel, notice } from "../ui";
import type { ConnectionForm } from "./connectionForm";
import type { Provider } from "./databases";

type Props = {
  form: ConnectionForm;
  providers: Provider[];
  // Whether the connection kept has options the fields do not show.
  holdsMore: boolean;
  // Whether a password is kept, which the page never has.
  passwordKept: boolean;
  onChange: (next: ConnectionForm) => void;
};

// A connection, field by field or as one string. The provider is already chosen, and
// shown even when it is the only one, since it says which kind of database this is.
export function ConnectionFields({ form, providers, holdsMore, passwordKept, onChange }: Props) {
  const { t } = useI18n();
  const set = (change: Partial<ConnectionForm>) => onChange({ ...form, ...change });

  return (
    <>
      <label className={fieldLabel}>
        <span>{t("databases.provider")}</span>
        <select className={field} value={form.provider} onChange={(event) => set({ provider: event.target.value })}>
          {providers.map((each) => (
            <option key={each.name} value={each.name}>
              {pieceText(t, each.label)}
            </option>
          ))}
        </select>
      </label>

      <Choice
        label={t("databases.entry")}
        options={[
          { text: t("databases.byFields"), chosen: form.entry === "fields", choose: () => set({ entry: "fields" }) },
          { text: t("databases.value"), chosen: form.entry === "value", choose: () => set({ entry: "value" }) },
        ]}
      />
      {holdsMore && <p className={notice}>{t("databases.holdsMore")}</p>}

      {form.entry === "value" ? (
        <HiddenField label={t("databases.value")} value={form.value} onChange={(value) => set({ value })}>
          {passwordKept && <span className={`block ${caption}`}>{t("databases.passwordAgain")}</span>}
        </HiddenField>
      ) : (
        <>
          <PlainField label={t("databases.server")} value={form.server} onChange={(server) => set({ server })} />
          <PlainField label={t("databases.database")} value={form.database} onChange={(database) => set({ database })} />
          <Choice
            label={t("databases.access")}
            options={[
              { text: t("databases.withLogin"), chosen: form.withLogin, choose: () => set({ withLogin: true }) },
              { text: t("databases.withAccount"), chosen: !form.withLogin, choose: () => set({ withLogin: false }) },
            ]}
          />
          {form.withLogin ? (
            <>
              <PlainField label={t("databases.login")} value={form.login} onChange={(login) => set({ login })} />
              <HiddenField label={t("databases.password")} value={form.password} onChange={(password) => set({ password })}>
                {passwordKept && <span className={`block ${caption}`}>{t("databases.passwordAgain")}</span>}
              </HiddenField>
            </>
          ) : (
            <p className={caption}>{t("databases.withAccountHint")}</p>
          )}
          <div className="space-y-1">
            <label className="flex min-h-11 cursor-pointer items-center gap-3 text-small text-text">
              <input
                type="checkbox"
                className="size-5 shrink-0 cursor-pointer accent-acid"
                checked={form.trustCertificate}
                onChange={(event) => set({ trustCertificate: event.target.checked })}
              />
              {t("databases.trust")}
            </label>
            <p className={caption}>{t("databases.trustHint")}</p>
          </div>
        </>
      )}
    </>
  );
}

type Option = { text: string; chosen: boolean; choose: () => void };

function Choice({ label, options }: { label: string; options: Option[] }) {
  const name = useId();
  return (
    <fieldset className="space-y-1">
      <legend className="text-small text-text-muted">{label}</legend>
      <div className="flex flex-wrap">
        {options.map((each) => (
          <label key={each.text} className={choice}>
            <input type="radio" name={name} className="sr-only" checked={each.chosen} onChange={each.choose} />
            {each.text}
          </label>
        ))}
      </div>
    </fieldset>
  );
}

type FieldProps = { label: string; value: string; onChange: (next: string) => void };

function PlainField({ label, value, onChange }: FieldProps) {
  return (
    <label className={fieldLabel}>
      <span>{label}</span>
      <input
        className={`${field} font-mono`}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        autoComplete="off"
        autoCapitalize="none"
        spellCheck={false}
      />
    </label>
  );
}

// Hidden as it is typed, since it holds a password, and kept out of the browser's
// password manager, which would offer it on the sign-in form.
function HiddenField({ label, value, onChange, children }: FieldProps & { children: ReactNode }) {
  const id = useId();
  return (
    <div className={fieldLabel}>
      <label htmlFor={id}>{label}</label>
      <input
        id={id}
        className={`${field} font-mono`}
        type="password"
        value={value}
        onChange={(event) => onChange(event.target.value)}
        autoComplete="new-password"
        spellCheck={false}
      />
      {children}
    </div>
  );
}
