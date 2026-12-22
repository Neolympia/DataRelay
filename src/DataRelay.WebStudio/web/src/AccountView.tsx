import { useState, type FormEvent, type ReactNode } from "react";
import { MinPasswordLength, send, type Refused } from "./access";
import { FormSection } from "./FormSection";
import { useI18n } from "./i18n";
import type { Language } from "./i18n/core";
import { LanguagePicker } from "./LanguagePicker";
import { useStill } from "./motion";
import { PageFrame } from "./PageFrame";
import { emptyPair, pairReady, PasswordPair } from "./PasswordPair";
import { Problem } from "./Problem";
import type { Key } from "./i18n/en";
import { grantTexts, overTheInstallation, roleTexts, type RoleAndGrants } from "./roles";
import { Switch } from "./Switch";
import { caption, field, fieldLabel, note, primary } from "./ui";
import { useLockedBy, useRefusal } from "./useRefusal";

type Props = {
  name: string;
  held: RoleAndGrants;
  version: string;
  onLanguage: (language: Language) => void;
  onStill: (still: boolean) => void;
  children?: ReactNode;
};

// What every signed-in person can do for themselves: see their role and grants and what they allow,
// choose the page's language and whether it moves, and change their password, which asks
// for the current one first. DataRelay's version is at the foot, where everybody can read
// it for a defect they report.
export function AccountView({ name, held, version, onLanguage, onStill, children }: Props) {
  const { t } = useI18n();
  const still = useStill();

  return (
    <PageFrame title={t("nav.account")} status={<p className="font-mono text-row text-text [overflow-wrap:anywhere]">{name}</p>}>
      {children}
      {/* Right under the page's rule, which needs no second one. */}
      <FormSection title={t("account.access")} ruled={false}>
        <AccessList held={held} />
      </FormSection>
      <FormSection title={t("language.label")}>
        <LanguagePicker onChange={onLanguage} />
      </FormSection>
      <FormSection title={t("motion.label")}>
        <Switch on={!still} onChange={(on) => onStill(!on)}>
          {t("motion.switch")}
        </Switch>
        <p className={caption}>{t("motion.hint")}</p>
      </FormSection>
      <PasswordSection />
      <FormSection title={t("account.version")}>
        <p className="font-mono text-small text-text [overflow-wrap:anywhere]">{version}</p>
      </FormSection>
    </PageFrame>
  );
}

// The role, those over the installation in acid, then each grant on top of it, each with
// the line on what it allows.
function AccessList({ held: { role, grants } }: { held: RoleAndGrants }) {
  const { t } = useI18n();
  const row = (key: string, texts: { name: Key; hint: Key }, accent: boolean) => (
    <li key={key} className="text-small">
      <span className={accent ? "text-acid" : "text-text"}>{t(texts.name)}</span>
      <span className="block text-label text-text-muted">{t(texts.hint)}</span>
    </li>
  );

  return (
    <ul className="space-y-3">
      {row(role, roleTexts[role], overTheInstallation(role))}
      {grants.map((grant) => row(grant, grantTexts[grant], false))}
    </ul>
  );
}

function PasswordSection() {
  const { t } = useI18n();
  const explain = useRefusal();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState(emptyPair);
  const [error, setError] = useState<Refused | null>(null);
  const [done, setDone] = useState(false);
  const locked = useLockedBy(error);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setDone(false);
    const outcome = await send("/api/access/password", { current, password: next.password });
    if (outcome.ok) {
      setCurrent("");
      setNext(emptyPair);
      setError(null);
      setDone(true);
    } else {
      setError(outcome);
    }
  }

  return (
    <FormSection title={t("account.change")} onSubmit={(event) => void submit(event)}>
      <label className={fieldLabel}>
        <span>{t("account.currentPassword")}</span>
        <input className={field} type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} required />
      </label>
      <PasswordPair value={next} onChange={setNext} label={t("account.newPassword")} />
      <p className={caption}>{t("access.passwordHint", { min: MinPasswordLength })}</p>
      <button type="submit" className={primary} disabled={locked || current === "" || !pairReady(next)}>
        {t("account.change")}
      </button>
      {error && !(error.code === "access.lockedOut" && !locked) && <Problem>{explain(error)}</Problem>}
      {done && <p className={note}>{t("account.changed")}</p>}
    </FormSection>
  );
}
