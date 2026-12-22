import { fireEvent, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import type { AuditFound } from "./audit";
import { AuditRow } from "./AuditRow";
import { noFieldPieces } from "./fieldPath";
import { show } from "./testing";

function found(intact: boolean): AuditFound {
  return {
    intact,
    entry: {
      sequence: 42,
      time: "2026-12-11T10:00:00Z",
      action: "RolesChanged",
      actor: { name: "Founder", via: "session", address: "10.0.0.7" },
      target: "Mario",
      reason: null,
      changes: [{ field: "Role", before: '"Observer"', after: '"Integrator"' }],
      detail: null,
      refers: null,
    },
  };
}

function row(entry: AuditFound) {
  show(
    <table>
      <tbody>
        <AuditRow found={entry} pieces={noFieldPieces} />
      </tbody>
    </table>,
  );
}

describe("AuditRow", () => {
  // Rule: an entry's row is opened by a button named after its action alone, which says
  // whether it is open; opened, it shows under the row what the row leaves out (the
  // address it came from, each value before and after), and closes again the same way.
  // Risk: an entry's changes that nobody can reach from the keyboard or a screen reader,
  // or a button named by its sign and found by nobody.
  it("opens the entry's detail under its row", () => {
    row(found(true));
    const open = screen.getByRole("button", { name: "Roles changed" });
    expect(open.getAttribute("aria-expanded")).toBe("false");
    expect(screen.queryByText(/10\.0\.0\.7/)).toBeNull();

    fireEvent.click(open);
    expect(open.getAttribute("aria-expanded")).toBe("true");
    const detail = screen.getByText(/10\.0\.0\.7/).closest("tr")!;
    within(detail).getByText("Observer");
    within(detail).getByText("Integrator");

    fireEvent.click(open);
    expect(screen.queryByText(/10\.0\.0\.7/)).toBeNull();
  });

  // Rule: an entry whose text no longer matches its hash says so in words in its own
  // row, and an intact one says nothing of the kind. Risk: an altered entry told by a
  // pink line alone, which a reader who cannot see the colour takes as evidence.
  it("says in words that an altered entry was changed", () => {
    row(found(false));
    screen.getByText("Changed after it was written: what follows is not what was recorded.");
  });

  // Rule: an intact entry carries no word of alteration. Risk: every entry marked as
  // altered, so the mark on a real one means nothing.
  it("says nothing of the kind for an intact entry", () => {
    row(found(true));
    expect(screen.queryByText(/Changed after it was written/)).toBeNull();
  });
});
