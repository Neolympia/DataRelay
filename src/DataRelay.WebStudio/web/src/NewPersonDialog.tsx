import { useState, type FormEvent } from "react";
import { AccessChoice } from "./AccessChoice";
import type { Refused } from "./access";
import { AccountPassword, accountPasswordReady } from "./AccountPassword";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import { emptyPair } from "./PasswordPair";
import { Problem } from "./Problem";
import { firstOffered, type OfferedRole, type RoleAndGrants } from "./roles";
import { ScrollBox } from "./ScrollBox";
import { useRefusal } from "./useRefusal";
import { accounts } from "./users";
import { field, fieldLabel, windowForm, windowFrame, windowMiddle, windowTitle } from "./ui";
import { WindowAnswers } from "./WindowAnswers";

type Props = { offer: OfferedRole[]; onCreated: () => void; onClose: () => void };

// A person: a name, a password typed twice and a role among those offered, the lowest to
// start with, with no grant.
export function NewPersonDialog({ offer, onCreated, onClose }: Props) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [name, setName] = useState("");
  const [password, setPassword] = useState(emptyPair);
  const [access, setAccess] = useState<RoleAndGrants>({ role: firstOffered(offer), grants: [] });
  const [error, setError] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);
  const ready = name !== "" && accountPasswordReady(password);

  async function create(event: FormEvent) {
    event.preventDefault();
    if (!ready) {
      return;
    }
    setBusy(true);
    const outcome = await accounts.createPerson(name, password.password, access.role, access.grants);
    setBusy(false);
    if (outcome.ok) {
      onCreated();
    } else {
      setError(outcome);
    }
  }

  return (
    <Modal
      onClose={onClose}
      labelledBy="new-person-title"
      onSubmit={(event) => void create(event)}
      className={`flex max-h-[85vh] ${windowForm} flex-col gap-4 ${windowFrame}`}
    >
      <h2 id="new-person-title" className={windowTitle}>
        {t("users.newPerson")}
      </h2>
      <ScrollBox className={windowMiddle}>
        <div className="space-y-6">
          <label className={fieldLabel}>
            <span>{t("users.name")}</span>
            <input className={field} value={name} onChange={(e) => setName(e.target.value)} autoComplete="off" data-autofocus />
          </label>
          <AccountPassword value={password} onChange={setPassword} />
          <AccessChoice offer={offer} value={access} onChange={setAccess} />
        </div>
      </ScrollBox>
      {error && <Problem>{explain(error)}</Problem>}
      <WindowAnswers confirm={t("users.create")} sign="addUser" disabled={busy || !ready} onCancel={onClose} />
    </Modal>
  );
}
