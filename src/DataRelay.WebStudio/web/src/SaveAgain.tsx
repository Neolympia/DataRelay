import { useState } from "react";
import type { Outcome, Refused } from "./access";
import { ChangeRefusal } from "./ChangeRefusal";
import { useI18n } from "./i18n";
import { Button } from "./Button";

type Props = { onSave: () => Promise<Outcome> };

// A file nobody is known to have saved, or a key saved, can be approved by nobody. Saved again as
// it is, it takes this person's name, and somebody else can approve it; the page reads it again by
// itself, so only a refusal is said here.
export function SaveAgain({ onSave }: Props) {
  const { t } = useI18n();
  const [refused, setRefused] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);

  async function save() {
    setBusy(true);
    const outcome = await onSave();
    setBusy(false);
    setRefused(outcome.ok ? null : outcome);
  }

  return (
    <>
      <Button type="button" look="primary" sign="save" disabled={busy} onClick={() => void save()}>
        {t("approval.saveAgain")}
      </Button>
      {refused && <ChangeRefusal refused={refused} />}
    </>
  );
}
