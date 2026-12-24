import type { FormEvent } from "react";
import type { GlyphName } from "./Glyph";
import { Modal } from "./Modal";
import { hint, windowDanger, windowFrame, windowNarrow, windowTitle } from "./ui";
import { WindowAnswers } from "./WindowAnswers";

type Props = {
  id: string;
  title: string;
  consequence: string;
  confirm: string;
  // The confirming button's, the same as on the button that asked.
  sign: GlyphName;
  busy: boolean;
  // A deletion or a loss, confirmed in the danger look; a change that only replaces asks plainly.
  danger?: boolean;
  onClose: () => void;
  onConfirm: (event: FormEvent) => void;
};

// Asks before something that cannot be taken back. Focus starts on Cancel, so
// Enter never does it.
export function ConfirmDialog({ id, title, consequence, confirm, sign, busy, danger = true, onClose, onConfirm }: Props) {
  return (
    <Modal onClose={onClose} labelledBy={id} onSubmit={onConfirm} className={`${windowNarrow} space-y-4 ${windowFrame} ${danger ? windowDanger : ""}`}>
      <h2 id={id} className={windowTitle}>
        {title}
      </h2>
      <p className={hint}>{consequence}</p>
      <WindowAnswers confirm={confirm} sign={sign} disabled={busy} onCancel={onClose} focus="cancel" danger={danger} />
    </Modal>
  );
}
