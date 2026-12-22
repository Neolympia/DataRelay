import type { ReactNode } from "react";
import type { Capability } from "./access";
import { BackupPlate, KeyCopyCell, SnapshotCell } from "./BackupPlate";
import { useI18n } from "./i18n";
import { readKeyCopy, type KeyCopyStatus } from "./keyCopy/keyCopy";
import { KeyCopySection } from "./keyCopy/KeyCopySection";
import { useCopyStatus } from "./keyCopy/useCopyStatus";
import { KeyPasswordsCell } from "./keyPasswords/KeyPasswordsCell";
import { PageFrame } from "./PageFrame";
import { PendingRestore } from "./snapshot/PendingRestore";
import { readSnapshot, type SnapshotStatus } from "./snapshot/snapshot";
import { SnapshotSections } from "./snapshot/SnapshotSections";

// What a part the person may not use reads: nothing, without asking the studio.
const notOffered = () => Promise.resolve(null);

type Props = { me: string; can: (capability: Capability) => boolean; children?: ReactNode };

// The Backup page: first whether the plant could be brought back (snapshot, key copy,
// key passwords, each for whoever may use it) on one tile; a restore waiting for the
// restart over everything else; then the forms in one grid, so every field has the same
// width.
export function BackupView({ me, can, children }: Props) {
  const { t } = useI18n();
  const snapshots = can("TakeSnapshots");
  const keyCopies = can("ManageKeyCopy");
  const snapshot = useCopyStatus<SnapshotStatus>(snapshots ? readSnapshot : notOffered);
  const keyCopy = useCopyStatus<KeyCopyStatus>(keyCopies ? readKeyCopy : notOffered);
  const pending = snapshot.status?.pending ?? null;

  return (
    <PageFrame title={t("nav.backup")} intro={t("backup.intro")}>
      {children}
      <BackupPlate>
        {snapshot.status && <SnapshotCell status={snapshot.status} date={snapshot.date} keyCopyHere={keyCopies} />}
        {keyCopy.status && <KeyCopyCell status={keyCopy.status} date={keyCopy.date} />}
        {can("ManageKeyPasswords") && <KeyPasswordsCell />}
      </BackupPlate>

      {(pending !== null || snapshot.status?.pendingUnreadable) && <PendingRestore snapshot={pending} date={snapshot.date} onCancelled={snapshot.reload} />}

      <div className="grid gap-12 lg:grid-cols-2">
        {snapshots && <SnapshotSections me={me} status={snapshot.status} restores={can("RestoreSnapshots")} onDone={snapshot.reload} />}
        {keyCopies && <KeyCopySection me={me} computer={keyCopy.status?.computer ?? ""} onDone={keyCopy.reload} />}
      </div>
    </PageFrame>
  );
}
