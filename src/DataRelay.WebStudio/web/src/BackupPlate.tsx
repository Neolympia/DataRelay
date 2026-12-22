import type { ReactNode } from "react";
import { keyCopyLook, snapshotLook } from "./backup";
import { useI18n } from "./i18n";
import type { KeyCopyStatus } from "./keyCopy/keyCopy";
import { PlateCell } from "./PlateCell";
import type { SnapshotStatus } from "./snapshot/snapshot";
import { hint } from "./ui";

// The backup's state on one cut tile, a cell for each part the person may use, so whether
// the plant could be brought back is answered before any form.
export function BackupPlate({ children }: { children: ReactNode }) {
  return (
    <div className="tile tile-head bg-(--face)">
      <div className="grid gap-6 p-4 sm:grid-cols-2 sm:gap-8 sm:p-6 lg:grid-cols-3">{children}</div>
    </div>
  );
}

type Dated = { date: (instant: string) => string };

// The snapshot: whether it is up to date, and when the last was taken. Whoever may not
// make the key copy is told here when one is due, since nobody else on the page will.
export function SnapshotCell({ status, date, keyCopyHere }: Dated & { status: SnapshotStatus; keyCopyHere: boolean }) {
  const { t } = useI18n();
  const look = snapshotLook(status);

  return (
    <PlateCell label={t("backup.snapshotCell")} shape={look.shape} colour={look.colour} word={t(look.word)}>
      {look.sentence !== null && <p className={`text-small ${look.colour}`}>{t(look.sentence)}</p>}
      <p className={hint}>{status.lastSnapshot ? t("snapshot.last", { when: date(status.lastSnapshot) }) : t("snapshot.noneYet")}</p>
      {status.keyCopyDue && !keyCopyHere && <p className="text-small text-warn">{t("snapshot.keyCopyDue")}</p>}
    </PlateCell>
  );
}

// The key copy: whether one opens the data kept here, and when the last was exported.
export function KeyCopyCell({ status, date }: Dated & { status: KeyCopyStatus }) {
  const { t } = useI18n();
  const look = keyCopyLook(status);

  return (
    <PlateCell label={t("backup.keyCopyCell")} shape={look.shape} colour={look.colour} word={t(look.word)}>
      {look.sentence !== null && <p className={`text-small ${look.colour}`}>{t(look.sentence)}</p>}
      <p className={hint}>{status.lastCopy ? t("keyCopy.lastCopy", { when: date(status.lastCopy) }) : t("keyCopy.noCopyYet")}</p>
    </PlateCell>
  );
}
