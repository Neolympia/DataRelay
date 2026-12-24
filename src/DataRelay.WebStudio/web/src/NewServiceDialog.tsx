import { useState, type FormEvent } from "react";
import { AccessChoice } from "./AccessChoice";
import type { Refused } from "./access";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import { Problem } from "./Problem";
import { firstOffered, type OfferedRole, type RoleAndGrants } from "./roles";
import { ScrollBox } from "./ScrollBox";
import { useRefusal } from "./useRefusal";
import { accounts } from "./users";
import { field, fieldLabel, hint, windowFrame, windowMiddle, windowNarrow, windowTitle } from "./ui";
import { WindowAnswers } from "./WindowAnswers";

type Props = { offer: OfferedRole[]; onCreated: (name: string) => void; onClose: () => void };

// A system that works through the API: its name and a role among those a service may hold,
// the lowest to start with; its keys are made in its own window, which opens next.
export function NewServiceDialog({ offer, onCreated, onClose }: Props) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [name, setName] = useState("");
  const [access, setAccess] = useState<RoleAndGrants>({ role: firstOffered(offer), grants: [] });
  const [error, setError] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);

  async function create(event: FormEvent) {
    event.preventDefault();
    if (name === "") {
      return;
    }
    setBusy(true);
    const outcome = await accounts.createService(name, access.role, access.grants);
    setBusy(false);
    if (outcome.ok) {
      onCreated(name);
    } else {
      setError(outcome);
    }
  }

  return (
    <Modal
      onClose={onClose}
      labelledBy="new-service-title"
      onSubmit={(event) => void create(event)}
      className={`flex max-h-[85vh] ${windowNarrow} flex-col gap-4 ${windowFrame}`}
    >
      <h2 id="new-service-title" className={windowTitle}>
        {t("users.newService")}
      </h2>
      <ScrollBox className={windowMiddle}>
        <div className="space-y-4">
          <p className={hint}>{t("users.serviceHint")}</p>
          <label className={fieldLabel}>
            <span>{t("users.name")}</span>
            <input className={field} value={name} onChange={(e) => setName(e.target.value)} autoComplete="off" data-autofocus />
          </label>
          <AccessChoice offer={offer} value={access} onChange={setAccess} />
        </div>
      </ScrollBox>
      {error && <Problem>{explain(error)}</Problem>}
      <WindowAnswers confirm={t("users.create")} sign="addService" disabled={busy || name === ""} onCancel={onClose} />
    </Modal>
  );
}
