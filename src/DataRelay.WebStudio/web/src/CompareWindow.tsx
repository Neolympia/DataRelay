import type { ReactNode } from "react";
import { useI18n } from "./i18n";
import { Modal } from "./Modal";
import { Button } from "./Button";
import { windowAnswers, windowFrame, windowTitle, windowWide } from "./ui";

type Props = {
  title: ReactNode;
  // How many fields differ, said under the title; null while it is not known.
  count: number | null;
  children: ReactNode;
  // What may be done with what is compared, beside Close.
  answer?: ReactNode;
  onClose: () => void;
};

// The id of the window's title, which also names the table of what differs.
export const compareTitle = "compare-title";

// The window two texts of a station are compared in: its title, how many fields differ,
// and what differs scrolling between them and the answers.
export function CompareWindow({ title, count, children, answer, onClose }: Props) {
  const { t } = useI18n();

  return (
    <Modal onClose={onClose} labelledBy={compareTitle} className={`flex max-h-[85vh] ${windowWide} flex-col gap-4 ${windowFrame}`}>
      <div className="space-y-1">
        <h2 id={compareTitle} className={windowTitle}>
          {title}
        </h2>
        {count !== null && count > 0 && <p className="font-mono text-label uppercase text-text-muted">{t("compare.count", { count })}</p>}
      </div>
      {children}
      <div className={windowAnswers}>
        <Button type="button" look="secondary" sign="close" onClick={onClose}>
          {t("compare.close")}
        </Button>
        {answer}
      </div>
    </Modal>
  );
}
