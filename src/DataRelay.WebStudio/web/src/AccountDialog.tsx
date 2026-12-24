import { useState } from "react";
import { MinPasswordLength, type Outcome, type Refused } from "./access";
import { AccessChoice } from "./AccessChoice";
import { FormSection } from "./FormSection";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import { emptyPair, pairReady, PasswordPair } from "./PasswordPair";
import { Problem } from "./Problem";
import type { OfferedRole, RoleAndGrants } from "./roles";
import { ScrollBox } from "./ScrollBox";
import { ServiceKeys } from "./ServiceKeys";
import { useConfirm } from "./useConfirm";
import { useRefusal } from "./useRefusal";
import { accounts, keySlotMark, type Account } from "./users";
import { caption, note, primary, secondary, windowForm, windowFrame, windowMiddle, windowTitle } from "./ui";

type Props = { account: Account; offer: OfferedRole[]; fresh: boolean; onChange: () => void; onClose: () => void };

// One account the person manages, everything that may change on it: its role and grants,
// among those the person may give, then either a new password (a person) or its keys (a
// system), then its deletion. Changing the access or a password signs that account out at
// once. The window stays open over the account as read again, and
// a refusal is said inside it, where the change was asked for.
export function AccountDialog({ account, offer, fresh, onChange, onClose }: Props) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [access, setAccess] = useState<RoleAndGrants>({ role: account.role, grants: account.grants });
  const [password, setPassword] = useState(emptyPair);
  const [error, setError] = useState<Refused | null>(null);
  const [saved, setSaved] = useState(false);
  const [ask, asking] = useConfirm();

  const mark = keySlotMark(account);
  const changed = access.role !== account.role || [...access.grants].sort().join() !== [...account.grants].sort().join();

  async function run(action: () => Promise<Outcome>, after?: () => void) {
    setError(null);
    setSaved(false);
    const outcome = await action();
    if (outcome.ok) {
      setSaved(true);
      after?.();
      onChange();
    } else {
      setError(outcome);
    }
  }

  const said = (
    <>
      {error && <Problem>{explain(error)}</Problem>}
      {saved && !error && <p className={note}>{t("users.saved")}</p>}
    </>
  );

  // The question is a window beside this one, not inside it.
  return (
    <>
      <Modal onClose={onClose} labelledBy="account-title" className={`flex max-h-[85vh] ${windowForm} flex-col gap-6 ${windowFrame}`}>
        <div className="space-y-1">
          {/* The window opens on its name, not on the role, which a stray arrow key would change. */}
          <h2 id="account-title" tabIndex={-1} data-autofocus={!fresh || undefined} className={`${windowTitle} break-words outline-none`}>
            {account.name}
          </h2>
          <p className={caption}>{account.service ? t("users.service") : t("users.person")}</p>
          {mark && <p className={`text-small ${account.keySlot ? "text-acid" : "text-text-muted"}`}>{t(mark)}</p>}
        </div>

        <ScrollBox className={windowMiddle}>
          <div className="space-y-10">
            <FormSection title={t("users.accessSection")} ruled={false}>
              <AccessChoice offer={offer} value={access} onChange={setAccess} />
              <button
                type="button"
                className={primary}
                disabled={!changed}
                onClick={() => void run(() => accounts.setAccess(account.name, access.role, access.grants))}
              >
                {t("users.saveAccess")}
              </button>
            </FormSection>

            {account.service ? (
              <FormSection title={t("users.keys")}>
                <ServiceKeys name={account.name} keys={account.keys ?? []} onChange={onChange} startHere={fresh} />
              </FormSection>
            ) : (
              <FormSection title={t("users.passwordSection")}>
                <PasswordPair value={password} onChange={setPassword} label={t("account.newPassword")} />
                <p className={caption}>{t("access.passwordHint", { min: MinPasswordLength })}</p>
                <button
                  type="button"
                  className={secondary}
                  disabled={!pairReady(password)}
                  onClick={() =>
                    void run(
                      () => accounts.setPassword(account.name, password.password),
                      () => setPassword(emptyPair),
                    )
                  }
                >
                  {t("users.resetPassword")}
                </button>
              </FormSection>
            )}

            <FormSection title={t("users.deleteSection")} intro={t("users.deleteConsequence")}>
              <button
                type="button"
                className={secondary}
                onClick={() =>
                  ask({ title: t("users.deleteTitle", { name: account.name }), consequence: t("users.deleteConsequence"), confirm: t("users.delete") }, () => {
                    void run(() => accounts.remove(account.name), onClose);
                  })
                }
              >
                {t("users.delete")}
              </button>
            </FormSection>
          </div>
        </ScrollBox>

        <div className="space-y-4">
          {said}
          <div className="flex justify-end">
            <button type="button" className={secondary} onClick={onClose}>
              {t("compare.close")}
            </button>
          </div>
        </div>
      </Modal>
      {asking}
    </>
  );
}
