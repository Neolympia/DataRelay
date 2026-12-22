import type { ComponentProps } from "react";
import type { Key } from "./i18n/en";
import type { KeyCopyStatus } from "./keyCopy/keyCopy";
import type { SnapshotStatus } from "./snapshot/snapshot";
import type { StatusMark } from "./StatusMark";

// How one part of the backup stands: a mark, its colour, a word and the sentence under it.
export type BackupLook = { shape: ComponentProps<typeof StatusMark>["shape"]; colour: string; word: Key; sentence: Key | null };

// A snapshot that cannot be taken says so first, since nothing else on it can be done;
// then one never taken or older than the data folder is due; else it is up to date.
export function snapshotLook(status: SnapshotStatus): BackupLook {
  if (!status.keyWorks) {
    return { shape: "warn", colour: "text-warn", word: "backup.keyUnavailable", sentence: "snapshot.keyUnavailable" };
  }
  if (status.snapshotDue) {
    return status.lastSnapshot === null
      ? { shape: "warn", colour: "text-warn", word: "backup.snapshotNeverMade", sentence: "snapshot.neverMade" }
      : { shape: "warn", colour: "text-warn", word: "backup.due", sentence: "snapshot.stale" };
  }
  return { shape: "filled", colour: "text-acid", word: "backup.snapshotUpToDate", sentence: null };
}

// A key copy never exported, or one the data key has outgrown, is due; else it is up to date.
export function keyCopyLook(status: KeyCopyStatus): BackupLook {
  if (status.copyDue) {
    return status.lastCopy === null
      ? { shape: "warn", colour: "text-warn", word: "backup.keyCopyNeverMade", sentence: "keyCopy.neverCopied" }
      : { shape: "warn", colour: "text-warn", word: "backup.due", sentence: "keyCopy.copyStale" };
  }
  return { shape: "filled", colour: "text-acid", word: "backup.keyCopyUpToDate", sentence: null };
}
