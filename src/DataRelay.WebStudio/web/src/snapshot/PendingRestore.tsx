import { useState } from "react";
import type { Refused } from "../access";
import { useI18n } from "../i18n";
import { Problem } from "../Problem";
import { StatusMark } from "../StatusMark";
import { Button } from "../Button";
import { facts, hint } from "../ui";
import { useRefusal } from "../useRefusal";
import { cancelRestore, type SnapshotSummary } from "./snapshot";

type Props = { snapshot: SnapshotSummary | null; date: (instant: string) => string; onCancelled: () => void };

// A snapshot brought back waits for the service's next start, which replaces the whole
// data folder whenever it comes: a cut tile over the forms, with what the file holds and
// the way to discard it. One that will not open says so in pink, with the same way out.
export function PendingRestore({ snapshot, date, onCancelled }: Props) {
  const { t } = useI18n();

  return (
    <section className="tile tile-head space-y-4 bg-(--face) p-5 sm:p-6">
      <p className={`flex items-center gap-2 font-mono text-label uppercase ${snapshot === null ? "text-hot" : "text-warn"}`}>
        <StatusMark shape={snapshot === null ? "diamond" : "warn"} />
        {t("snapshot.restartPendingShort")}
      </p>
      {snapshot === null ? (
        <p className="max-w-[65ch] text-small text-hot">{t("snapshot.pendingUnreadable")}</p>
      ) : (
        <>
          <p className="max-w-[65ch] text-small text-text">{t("snapshot.restartPending")}</p>
          <dl className={facts}>
            <dt className="text-text-muted">{t("snapshot.madeOn")}</dt>
            <dd className="text-text">{t("snapshot.madeOnValue", { computer: snapshot.computer, when: date(snapshot.madeAt) })}</dd>
            <dt className="text-text-muted">{t("snapshot.stations")}</dt>
            <dd className="text-text [overflow-wrap:anywhere]">{snapshot.stations.join(", ") || "–"}</dd>
            <dt className="text-text-muted">{t("snapshot.credentials")}</dt>
            <dd className="text-text [overflow-wrap:anywhere]">{snapshot.credentials.join(", ") || "–"}</dd>
            <dt className="text-text-muted">{t("snapshot.accounts")}</dt>
            <dd className="text-text">{snapshot.accounts}</dd>
            <dt className="text-text-muted">{t("snapshot.protocolFiles")}</dt>
            <dd className="text-text">{snapshot.protocolFiles}</dd>
          </dl>
          <p className={hint}>{t(snapshot.copiesAuditLog ? "snapshot.setsAuditCopy" : "snapshot.stopsAuditCopy")}</p>
          <p className={hint}>{t(snapshot.fourEyes ? "snapshot.fourEyesOn" : "snapshot.fourEyesOff")}</p>
          {/* Who asked for the restore is not told here, so what depends on it is said for both. */}
          <p className={hint}>{t("snapshot.ownersOnly")}</p>
          <p className={hint}>{t("snapshot.keysBack")}</p>
          {snapshot.httpsCertificate && <p className={hint}>{t("snapshot.bringsHttpsCertificate")}</p>}
        </>
      )}
      <CancelRestore onCancelled={onCancelled} />
    </section>
  );
}

function CancelRestore({ onCancelled }: { onCancelled: () => void }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);

  async function cancel() {
    setBusy(true);
    const outcome = await cancelRestore();
    setBusy(false);
    // Discarded elsewhere meanwhile comes to the same thing.
    if (outcome.ok || outcome.code === "snapshot.nothingPending") {
      onCancelled();
    } else {
      setError(outcome);
    }
  }

  return (
    <>
      <Button type="button" look="secondary" sign="remove" className="max-sm:w-full" disabled={busy} onClick={() => void cancel()}>
        {t("snapshot.cancel")}
      </Button>
      {error && <Problem>{explain(error)}</Problem>}
    </>
  );
}
