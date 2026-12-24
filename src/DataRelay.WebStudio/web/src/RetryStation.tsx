import { Button, type ButtonLook } from "./Button";
import { useState } from "react";
import type { Refused } from "./access";
import { ChangeRefusal } from "./ChangeRefusal";
import { useI18n } from "./i18n";
import { stations } from "./stations";
type Props = { name: string; look: ButtonLook };

// A running station waiting to reach its PLC tries again now, rather than at
// the end of a wait that grows to 30 seconds, once somebody has removed the
// cause: the PLC powered on, its cable back. The state shown changes by
// itself when the station connects, so only a refusal is said here. Its look comes
// from the head, which keeps one primary action.
export function RetryStation({ name, look }: Props) {
  const { t } = useI18n();
  const [refused, setRefused] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);

  async function retry() {
    setBusy(true);
    const outcome = await stations.retry(name);
    setBusy(false);
    setRefused(outcome.ok ? null : outcome);
  }

  return (
    <>
      <Button type="button" look={look} sign="again" disabled={busy} onClick={() => void retry()}>
        {t("retry.now")}
      </Button>
      {refused && <ChangeRefusal refused={refused} />}
    </>
  );
}
