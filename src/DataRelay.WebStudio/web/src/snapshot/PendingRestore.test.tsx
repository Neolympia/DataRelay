import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { show } from "../testing";
import { PendingRestore } from "./PendingRestore";

const held = {
  madeAt: "2026-12-11T10:00:00Z",
  computer: "PLANT-PC",
  stations: ["Line1"],
  credentials: [],
  accounts: 2,
  copiesAuditLog: false,
  fourEyes: false,
  httpsCertificate: false,
  protocolFiles: 0,
};

describe("PendingRestore", () => {
  // Rule: while a snapshot waits for the restart, the page says that the API keys revoked
  // since it was taken will work again; of one that will not open, which brings nothing
  // back, it does not. Risk: a key revoked because it had leaked opens DataRelay again and
  // whoever restores never thinks of it.
  it("says that revoked keys come back", () => {
    const { unmount } = show(<PendingRestore snapshot={held} date={(instant) => instant} onCancelled={() => {}} />);
    screen.getByText(/API keys revoked since the snapshot/);
    unmount();

    show(<PendingRestore snapshot={null} date={(instant) => instant} onCancelled={() => {}} />);
    expect(screen.queryByText(/API keys revoked/)).toBeNull();
  });
});
