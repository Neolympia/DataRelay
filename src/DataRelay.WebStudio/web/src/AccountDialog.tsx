import { useState } from "react";
import type { Outcome, Refused } from "./access";
import { AccessChoice } from "./AccessChoice";
import { AccountPassword, accountPasswordReady } from "./AccountPassword";
import { FormSection } from "./FormSection";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import { emptyPair } from "./PasswordPair";
import { Problem } from "./Problem";
import type { OfferedRole, RoleAndGrants } from "./roles";
import { ScrollBox } from "./ScrollBox";
import { ServiceKeys } from "./ServiceKeys";
import { useConfirm } from "./useConfirm";
import { useRefusal } from "./useRefusal";
import { accounts, keySlotMark, type Account } from "./users";
import { Button } from "./Button";
import { caption, hint, note, windowForm, windowFrame, windowMiddle, windowTitle } from "./ui";

type Props = { account: Account; offer: OfferedRole[]; fresh: boolean; onChange: () => void; onClose: () => void };

// One account the person manages, everything that may change on it: its role and grants,
// among those the person may give this account, then either a new password (a person) or its keys (a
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

  const open = offer.filter(({ role }) => account.roles.includes(role));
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
              <AccessChoice offer={open} value={access} onChange={setAccess} />
              {open.length < offer.length && <p className={hint}>{t("users.roleNeedsNewAccount")}</p>}
              <Button
                type="button"
                look="primary"
                sign="save"
                disabled={!changed}
                onClick={() => void run(() => accounts.setAccess(account.name, access.role, access.grants))}
              >
                {t("users.saveAccess")}
              </Button>
            </FormSection>

            {account.service ? (
              <FormSection title={t("users.keys")}>
                <ServiceKeys name={account.name} keys={account.keys ?? []} onChange={onChange} startHere={fresh} />
              </FormSection>
            ) : (
              <FormSection title={t("users.passwordSection")}>
                <AccountPassword value={password} onChange={setPassword} label={t("account.newPassword")} />
                <Button
                  type="button"
                  look="secondary"
                  sign="password"
                  disabled={!accountPasswordReady(password)}
                  onClick={() =>
                    void run(
                      () => accounts.setPassword(account.name, password.password),
                      () => setPassword(emptyPair),
                    )
                  }
                >
                  {t("users.resetPassword")}
                </Button>
              </FormSection>
            )}

            <FormSection title={t("users.deleteSection")} intro={t("users.deleteConsequence")}>
              <Button
                type="button"
                look="secondary"
                sign="remove"
                onClick={() =>
                  ask(
                    {
                      title: t("users.deleteTitle", { name: account.name }),
                      consequence: t("users.deleteConsequence"),
                      confirm: t("users.delete"),
                      sign: "remove",
                    },
                    () => {
                      void run(() => accounts.remove(account.name), onClose);
                    },
                  )
                }
              >
                {t("users.delete")}
              </Button>
            </FormSection>
          </div>
        </ScrollBox>

        <div className="space-y-4">
          {said}
          <div className="flex justify-end">
            <Button type="button" look="secondary" sign="close" onClick={onClose}>
              {t("compare.close")}
            </Button>
          </div>
        </div>
      </Modal>
      {asking}
    </>
  );
}
