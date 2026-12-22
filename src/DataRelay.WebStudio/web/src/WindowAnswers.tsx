import { useI18n } from "./i18n";
import { danger as dangerLook, primary, secondary, windowAnswers } from "./ui";

// A window that confirms a deletion or a stop says so with its confirming button.
type Props = { confirm: string; disabled: boolean; onCancel: () => void; focus?: "cancel" | "confirm"; danger?: boolean };

// The two answers at the foot of a window that submits: Cancel, then what the
// window asks for, its one primary action. Where it opens on one of them, the
// window starts there, as a confirmation starts on Cancel so Enter never does it.
export function WindowAnswers({ confirm, disabled, onCancel, focus, danger = false }: Props) {
  const { t } = useI18n();
  return (
    <div className={windowAnswers}>
      <button type="button" className={secondary} onClick={onCancel} data-autofocus={focus === "cancel" || undefined}>
        {t("stations.cancel")}
      </button>
      <button type="submit" className={danger ? dangerLook : primary} disabled={disabled} data-autofocus={focus === "confirm" || undefined}>
        {confirm}
      </button>
    </div>
  );
}
