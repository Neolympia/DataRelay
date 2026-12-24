import { useState } from "react";
import type { Outcome, Refused } from "../access";
import { GivenName } from "../GivenName";
import { useI18n } from "../i18n";
import { Modal } from "../Modal";
import { Button } from "../Button";
import { hint, windowAnswers, windowDanger, windowFrame, windowNarrow, windowTitle } from "../ui";
import { useSaveRefusal } from "../useRefusal";
import { Problem } from "../Problem";

type Props = {
  name: string;
  named: boolean;
  onConfirm: () => Promise<Outcome<unknown>>;
  onClose: () => void;
};

// Asks only to confirm, with no reason: like every save from the editor it
// changes the station's file, which the audit log records, and not what
// runs on the plant.
export function DeleteTransactionDialog({ name, named, onConfirm, onClose }: Props) {
  const { t, tn } = useI18n();
  const explainRefusal = useSaveRefusal();
  const [refused, setRefused] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);

  async function confirm() {
    setBusy(true);
    const outcome = await onConfirm();
    setBusy(false);
    if (!outcome.ok) {
      setRefused(outcome);
    }
  }

  return (
    <Modal onClose={onClose} labelledBy="delete-transaction-title" className={`${windowNarrow} space-y-4 ${windowFrame} ${windowDanger}`}>
      <h2 id="delete-transaction-title" className={windowTitle}>
        {tn("prog.deleteTitle", { name: <GivenName name={name} named={named} /> })}
      </h2>
      <p className={hint}>{t("prog.deleteConsequence")}</p>

      {refused && <Problem>{t("prog.deleteFailed", { message: explainRefusal(refused) })}</Problem>}

      <div className={windowAnswers}>
        <Button type="button" look="secondary" sign="close" onClick={onClose} data-autofocus>
          {t("stations.cancel")}
        </Button>
        <Button type="button" look="danger" sign="remove" disabled={busy} onClick={() => void confirm()}>
          {t("prog.delete")}
        </Button>
      </div>
    </Modal>
  );
}
