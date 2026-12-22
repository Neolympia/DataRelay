import { describe, expect, it } from "vitest";
import { keyCopyLook, snapshotLook } from "./backup";
import type { SnapshotStatus } from "./snapshot/snapshot";

const snapshot: SnapshotStatus = {
  lastSnapshot: "2026-12-01T10:00:00Z",
  snapshotDue: false,
  keyWorks: true,
  pending: null,
  pendingUnreadable: false,
  keyCopyDue: false,
  computer: "PC-1",
};

describe("snapshotLook", () => {
  // A snapshot that cannot be taken because the data key does not work says so
  // before anything else; one never taken and one older than the data folder
  // are due, each in its own words and with the warning's triangle; only one
  // taken since the last change is up to date, with the acid square. Risk: a
  // backup read as done while nothing could restore the plant.
  it("says whether the snapshot is up to date, due, or cannot be taken", () => {
    expect(snapshotLook(snapshot)).toMatchObject({ shape: "filled", word: "backup.snapshotUpToDate" });
    expect(snapshotLook({ ...snapshot, snapshotDue: true })).toMatchObject({ shape: "warn", word: "backup.due", sentence: "snapshot.stale" });
    expect(snapshotLook({ ...snapshot, snapshotDue: true, lastSnapshot: null })).toMatchObject({
      word: "backup.snapshotNeverMade",
      sentence: "snapshot.neverMade",
    });
    expect(snapshotLook({ ...snapshot, snapshotDue: true, keyWorks: false })).toMatchObject({ shape: "warn", word: "backup.keyUnavailable" });
  });
});

describe("keyCopyLook", () => {
  // A key copy never exported, or one the data key has outgrown, is due in its
  // own words with the warning's triangle; otherwise it is up to date. Risk: a
  // lost data key with no copy that opens the snapshots.
  it("says whether the key copy is up to date or due", () => {
    expect(keyCopyLook({ lastCopy: "2026-12-01T10:00:00Z", copyDue: false, computer: "PC-1" })).toMatchObject({
      shape: "filled",
      word: "backup.keyCopyUpToDate",
    });
    expect(keyCopyLook({ lastCopy: "2026-12-01T10:00:00Z", copyDue: true, computer: "PC-1" })).toMatchObject({
      word: "backup.due",
      sentence: "keyCopy.copyStale",
    });
    expect(keyCopyLook({ lastCopy: null, copyDue: true, computer: "PC-1" })).toMatchObject({
      word: "backup.keyCopyNeverMade",
      sentence: "keyCopy.neverCopied",
    });
  });
});
