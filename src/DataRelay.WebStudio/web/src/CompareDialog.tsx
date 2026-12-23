import type { ReactNode } from "react";
import { CompareWindow, compareTitle } from "./CompareWindow";
import { Comparison } from "./Comparison";
import { useI18n } from "./i18n";
import type { Difference } from "./stations";

type Props = { title: ReactNode; differences: Difference[]; station: unknown; onClose: () => void };

// What differs between what runs and the file. Only to read: applying stays beside it on
// the station's page, in one place. Station is the file, which names the steps.
export function CompareDialog({ title, differences, station, onClose }: Props) {
  const { t } = useI18n();

  return (
    <CompareWindow title={title} count={differences.length} onClose={onClose}>
      <Comparison
        labelledBy={compareTitle}
        sides={{ before: t("compare.online"), after: t("compare.offline") }}
        differences={differences.map(({ path, online, offline }) => ({ path, before: online, after: offline }))}
        same={t("compare.none")}
        station={station}
      />
    </CompareWindow>
  );
}
