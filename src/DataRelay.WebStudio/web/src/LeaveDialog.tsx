import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import type { Leaving } from "./route";
import { hint, primary, secondary, windowAnswers, windowFrame, windowNarrow, windowTitle } from "./ui";

// Staying is the answer that loses nothing, so it is the one Escape, a click
// outside and Enter give. Saving is not offered here: a save can be refused,
// and its refusal belongs on the page that shows what was refused.
export function LeaveDialog({ stay, leave }: Leaving) {
  const { t } = useI18n();

  return (
    <Modal onClose={stay} labelledBy="leave-title" className={`${windowNarrow} space-y-4 ${windowFrame}`}>
      <h2 id="leave-title" className={windowTitle}>
        {t("leave.title")}
      </h2>
      <p className={hint}>{t("leave.body")}</p>
      <div className={windowAnswers}>
        <button type="button" className={secondary} onClick={stay} data-autofocus>
          {t("leave.stay")}
        </button>
        <button type="button" className={primary} onClick={leave}>
          {t("leave.leave")}
        </button>
      </div>
    </Modal>
  );
}
