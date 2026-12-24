import { useState, type FormEvent } from "react";
import type { Outcome, Refused } from "./access";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import { newNameProblem, type StationFile } from "./transactions";
import { field, fieldLabel, windowFrame, windowNarrow, windowTitle } from "./ui";
import { WindowAnswers } from "./WindowAnswers";
import { useSaveRefusal } from "./useRefusal";
import { Problem } from "./Problem";

type Props = {
  file: StationFile;
  onCreate: (name: string) => Promise<Outcome<unknown>>;
  onCreated: (name: string) => void;
  onClose: () => void;
};

// Only the name: the transaction is written inside its own page, which opens
// once it is in the file.
export function NewTransactionDialog({ file, onCreate, onCreated, onClose }: Props) {
  const { t } = useI18n();
  const explainRefusal = useSaveRefusal();
  const [name, setName] = useState("");
  const [refused, setRefused] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);
  const nameProblem = newNameProblem(file, name);

  async function create(event: FormEvent) {
    event.preventDefault();
    if (nameProblem !== null) {
      return;
    }
    setBusy(true);
    const outcome = await onCreate(name.trim());
    setBusy(false);
    if (outcome.ok) {
      onCreated(name.trim());
    } else {
      setRefused(outcome);
    }
  }

  return (
    <Modal onClose={onClose} labelledBy="new-transaction-title" onSubmit={(event) => void create(event)} className={`${windowNarrow} space-y-4 ${windowFrame}`}>
      <h2 id="new-transaction-title" className={windowTitle}>
        {t("tx.add")}
      </h2>

      <label className={fieldLabel}>
        <span>{t("tx.name")}</span>
        <input className={field} value={name} onChange={(e) => setName(e.target.value)} data-autofocus />
      </label>

      {nameProblem === "taken" && <Problem>{t("tx.nameTaken")}</Problem>}
      {refused && <Problem>{t("prog.saveFailed", { message: explainRefusal(refused) })}</Problem>}

      <WindowAnswers confirm={t("stations.create")} sign="add" disabled={busy || nameProblem !== null} onCancel={onClose} />
    </Modal>
  );
}
