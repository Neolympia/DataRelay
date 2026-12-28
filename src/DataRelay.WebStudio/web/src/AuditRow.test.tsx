import { cleanup, fireEvent, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import type { AuditFound } from "./audit";
import { AuditRow } from "./AuditRow";
import { noFieldPieces } from "./fieldPath";
import { show } from "./testing";

type Changes = AuditFound["entry"]["changes"];

const roleChange: Changes = [{ field: "Role", before: '"Observer"', after: '"Integrator"' }];

function found(intact: boolean, changes: Changes = roleChange): AuditFound {
  return {
    intact,
    entry: {
      sequence: 42,
      time: "2026-12-11T10:00:00Z",
      action: "RolesChanged",
      actor: { name: "Founder", via: "session", address: "10.0.0.7" },
      target: "Mario",
      reason: null,
      changes,
      detail: null,
      refers: null,
    },
  };
}

function row(entry: AuditFound) {
  show(
    <ol>
      <AuditRow found={entry} pieces={noFieldPieces} />
    </ol>,
  );
}

describe("AuditRow", () => {
  // Rule: an entry's row is opened by a button named after its action alone, which says
  // whether it is open; opened, it shows under the row what the row leaves out (the
  // address it came from), and closes again the same way. Risk: facts of an entry that
  // nobody can reach from the keyboard or a screen reader, or a button named by its sign
  // and found by nobody.
  it("opens the entry's detail under its row", () => {
    row(found(true));
    const open = screen.getByRole("button", { name: "Roles changed" });
    expect(open.getAttribute("aria-expanded")).toBe("false");
    expect(screen.queryByText(/10\.0\.0\.7/)).toBeNull();

    fireEvent.click(open);
    expect(open.getAttribute("aria-expanded")).toBe("true");
    screen.getByText(/10\.0\.0\.7/);

    fireEvent.click(open);
    expect(screen.queryByText(/10\.0\.0\.7/)).toBeNull();
  });

  // Rule: a wrong password, or a lock, that names no account says that no account has the
  // name, in the row and in what it opens; any other entry about nothing says nothing.
  // Risk: the entries of somebody trying names read as if a part of them were lost.
  it.each([
    ["WrongPassword", 2],
    ["LockedOut", 2],
    ["SignedIn", 0],
  ] as const)("says of %s without a name that no account has it", (action, times) => {
    const entry = found(true, null);
    row({ ...entry, entry: { ...entry.entry, action, target: null } });
    fireEvent.click(screen.getByRole("button", { expanded: false }));

    expect(screen.queryAllByText("a name no account has")).toHaveLength(times);
  });

  // Rule: what an entry is about, who acted, why, and the fields that changed are shown with
  // the characters nobody sees written as their codes, as its values are. Tried with a space
  // of no width in each. Risk: the change of one transaction, or the act of one account, read
  // as another's whose name looks the same.
  it("shows what cannot be seen in a name", () => {
    const unseen = (name: string) => `${name}${String.fromCharCode(0x200b)}`;
    const entry = found(true, [{ field: `Transactions["${unseen("Load")}"].Name`, before: null, after: "1" }]);
    row({
      ...entry,
      entry: {
        ...entry.entry,
        action: "StationSaved",
        target: unseen("Line"),
        reason: unseen("Why"),
        detail: unseen("What"),
        actor: { name: unseen("Mario"), via: "session", address: null },
      },
    });
    fireEvent.click(screen.getByRole("button", { expanded: false }));

    for (const name of ["Load", "Line", "Why", "What", "Mario"]) {
      expect(document.body.textContent).toContain(`${name}\\u200B`);
      expect(document.body.textContent).not.toContain(unseen(name));
    }
  });

  // Rule: the way in stands in an element of its own beside the name, never in one text with
  // it. Risk: an account called "DataRelay itself" whose changes read as notes DataRelay
  // made on its own.
  it("keeps a name apart from the way in", () => {
    const by = (name: string | null, via: string) => {
      const entry = found(true);
      row({ ...entry, entry: { ...entry.entry, actor: { name, via, address: null } } });
      const shown = screen.getByText("DataRelay itself").tagName;
      cleanup();
      return shown;
    };
    expect(by("DataRelay itself", "session")).toBe("BDI");
    expect(by(null, "dataRelay")).toBe("SPAN");
  });

  // Rule: a closed row already shows what changed, the value taken out and the one put in
  // marked as such in the page's structure, and a screen reader hears each whole after the
  // word Before or After. Risk: a change nobody notices because it takes a click to see, or
  // an old value told from the new one by its colour alone.
  it("shows each change without opening the entry", () => {
    row(found(true));
    expect(screen.getByText("Observer").tagName).toBe("DEL");
    expect(screen.getByText("Integrator").tagName).toBe("INS");
    screen.getByText("Before Observer After Integrator");
  });

  // Rule: a value of many lines is counted in the closed row, by the lines that went out and
  // came in, and is read whole under it once opened. Risk: a transaction added to a station
  // that buries every other entry, or one the auditor is told of and cannot read.
  it("counts a long value and shows it whole once opened", () => {
    row(found(true, [{ field: "Something", before: '{"a":1,"b":1}', after: '{"a":2,"b":1,"c":1}' }]));
    screen.getByText("−2 lines");
    screen.getByText("+3 lines");
    expect(screen.queryByText(/"c": 1/)).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Roles changed" }));
    screen.getByText(/"c": 1/);
  });

  // Rule: a closed row lists the first changes of an entry and says how many more there are,
  // and opened lists them all; it never says one more, whose line it lists instead. Risk: a
  // station's first save that fills the screen, or changes left out without a word.
  it("says how many changes a closed row leaves out", () => {
    const numbered = (count: number): Changes => Array.from({ length: count }, (_, at) => ({ field: `Field${at}`, before: null, after: String(at) }));
    row(found(true, numbered(9)));
    screen.getByText("3 more changes");
    expect(screen.queryByText("Field8")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Roles changed" }));
    screen.getByText("Field8");
    expect(screen.queryByText(/more change/)).toBeNull();

    cleanup();
    row(found(true, numbered(7)));
    screen.getByText("Field6");
    expect(screen.queryByText(/more change/)).toBeNull();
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
