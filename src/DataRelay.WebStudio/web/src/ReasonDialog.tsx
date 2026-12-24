import { useState, type FormEvent, type ReactNode } from "react";
import type { Outcome, Refused } from "./access";
import { ChangeRefusal } from "./ChangeRefusal";
import type { GlyphName } from "./Glyph";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import { caption, field, fieldLabel, hint, windowFrame, windowNarrow, windowDanger, windowTitle } from "./ui";
import { WindowAnswers } from "./WindowAnswers";

// As the server holds it (ChangeReason.MaxLength), so a longer reason is cut
// while typing rather than refused after.
const maxReason = 1000;

type Props<T> = {
  title: ReactNode;
  // What the change does to the plant, said before it is made.
  consequence: string;
  confirm: string;
  // The confirming button's, the same as on the button that asked.
  sign: GlyphName;
  // A change whose effect is plain from what it acts on welcomes a reason
  // but does not ask for one.
  optional?: boolean;
  // A deletion or a stop, confirmed in the danger look.
  danger?: boolean;
  onConfirm: (reason: string) => Promise<Outcome<T>>;
  onDone: (data: T) => void;
  onClose: () => void;
  // What the change acts on, shown under its consequence for a last look before it is made.
  children?: ReactNode;
};

// A change to what runs on the plant: a deliberate act, so it asks why, and
// the reason goes into the audit log with it. Stopping asks for nothing more,
// such as the station's name typed again: a PLC already has to cope with an
// answer that never comes, so taking a station off is not what puts the
// plant at risk. A change to a PLC certificate uses the same dialog with the
// reason optional. A refusal stays in the dialog with what the server found,
// so the reason typed is not lost.
export function ReasonDialog<T>({ title, consequence, confirm, sign, optional = false, danger = false, onConfirm, onDone, onClose, children }: Props<T>) {
  const { t } = useI18n();
  const [reason, setReason] = useState("");
  const [refused, setRefused] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = await onConfirm(reason.trim());
    setBusy(false);
    if (outcome.ok) {
      onDone(outcome.data);
    } else {
      setRefused(outcome);
    }
  }

  return (
    <Modal
      onClose={onClose}
      labelledBy="reason-title"
      onSubmit={(event) => void submit(event)}
      className={`${windowNarrow} space-y-4 ${windowFrame} ${danger ? windowDanger : ""}`}
    >
      <h2 id="reason-title" className={windowTitle}>
        {title}
      </h2>
      <p className={hint}>{consequence}</p>
      {children}

      <label className={fieldLabel}>
        <span>{t(optional ? "change.reasonOptional" : "change.reason")}</span>
        <textarea className={field} rows={3} value={reason} maxLength={maxReason} onChange={(e) => setReason(e.target.value)} data-autofocus />
        <span className={`block ${caption}`}>{t("change.reasonHint")}</span>
      </label>

      {refused && <ChangeRefusal refused={refused} />}

      <WindowAnswers confirm={confirm} sign={sign} disabled={busy || (!optional && reason.trim() === "")} onCancel={onClose} danger={danger} />
    </Modal>
  );
}
