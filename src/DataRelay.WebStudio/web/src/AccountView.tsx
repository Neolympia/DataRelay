import { useState, type FormEvent, type ReactNode } from "react";
import { send, type Refused } from "./access";
import { AccountPassword, accountPasswordReady } from "./AccountPassword";
import { FormSection } from "./FormSection";
import { useI18n } from "./i18n";
import type { Language } from "./i18n/core";
import { LanguageChoice } from "./LanguageChoice";
import { useStill } from "./motion";
import { PageFrame } from "./PageFrame";
import { emptyPair } from "./PasswordPair";
import { Problem } from "./Problem";
import type { Key } from "./i18n/en";
import { RoleEmblem } from "./RoleEmblem";
import { grantTexts, roleTexts, type RoleAndGrants } from "./roles";
import { Switch } from "./Switch";
import { Button } from "./Button";
import { caption, field, fieldLabel, note } from "./ui";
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
        <LanguageChoice onChange={onLanguage} />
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

// The role after its emblem, then each grant on top of it, on the same edge as the role's
// words, each with the line on what it allows.
function AccessList({ held: { role, grants } }: { held: RoleAndGrants }) {
  const { t } = useI18n();
  const words = (texts: { name: Key; hint: Key }) => (
    <span className="min-w-0 text-small text-text">
      {t(texts.name)}
      <span className="block text-label text-text-muted">{t(texts.hint)}</span>
    </span>
  );

  return (
    <ul className="space-y-3">
      <li className="flex gap-3">
        <RoleEmblem of={role} className="mt-1" />
        {words(roleTexts[role])}
      </li>
      {grants.map((grant) => (
        <li key={grant} className="pl-10">
          {words(grantTexts[grant])}
        </li>
      ))}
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
      <AccountPassword value={next} onChange={setNext} label={t("account.newPassword")} />
      <Button type="submit" look="primary" sign="password" disabled={locked || current === "" || !accountPasswordReady(next)}>
        {t("account.change")}
      </Button>
      {error && !(error.code === "access.lockedOut" && !locked) && <Problem>{explain(error)}</Problem>}
      {done && <p className={note}>{t("account.changed")}</p>}
    </FormSection>
  );
}
