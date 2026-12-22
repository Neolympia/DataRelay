import type { Refused } from "./access";
import { FindingList } from "./FindingList";
import { useI18n } from "./i18n";
import { useRefusal } from "./useRefusal";
import { Problem } from "./Problem";

type Props = { refused: Refused };

// A change to a station refused: with what the server found in it, each
// finding with the field it is about, or with the one reason it gave.
export function ChangeRefusal({ refused }: Props) {
  const { t } = useI18n();
  const explainRefusal = useRefusal();
  return refused.errors.length > 0 ? (
    <Problem>
      <FindingList heading={t("change.refused", { count: refused.errors.length })} items={refused.errors} />
    </Problem>
  ) : (
    <Problem>{explainRefusal(refused)}</Problem>
  );
}
