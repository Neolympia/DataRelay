import type { ReactNode } from "react";
import { CompareWindow, compareTitle } from "./CompareWindow";
import { Comparison } from "./Comparison";
import { useI18n } from "./i18n";
import type { Difference } from "./stations";

type Props = {
  title: ReactNode;
  differences: Difference[];
  // The file, which names the steps.
  station: unknown;
  // An approval, for whoever may give one, and why it was refused.
  answer?: ReactNode;
  refusal?: ReactNode;
  onClose: () => void;
};

// What differs between what runs and the file. Applying stays beside it on the station's
// page, in one place; approving is done here alone, with what it lets through in sight.
export function CompareDialog({ title, differences, station, answer, refusal, onClose }: Props) {
  const { t } = useI18n();

  return (
    <CompareWindow title={title} count={differences.length} answer={answer} onClose={onClose}>
      <Comparison
        labelledBy={compareTitle}
        sides={{ before: t("compare.online"), after: t("compare.offline") }}
        differences={differences.map(({ path, online, offline }) => ({ path, before: online, after: offline }))}
        same={t("compare.none")}
        station={station}
      />
      {refusal}
    </CompareWindow>
  );
}
