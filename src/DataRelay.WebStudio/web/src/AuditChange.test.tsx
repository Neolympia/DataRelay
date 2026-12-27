import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ChangeInLines, ChangeInRow } from "./AuditChange";
import { show } from "./testing";

// A space of no width, and the code it is to be shown as.
const hidden = String.fromCodePoint(0x200b);
const code = ["\\", "u200B"].join("");

describe("a change of the audit log", () => {
  // Rule: a character that is not seen is shown as its code in a value inside
  // a row, on either side, and in one read under it line by line. Risk: an
  // auditor who reads two names that differ only by such a character as the
  // same one.
  it("shows what cannot be seen as its code", () => {
    show(
      <ul>
        <ChangeInRow change={{ field: "server", name: "Server", before: "sql01", after: `sql${hidden}01` }} />
        <ChangeInLines change={{ field: "note", name: "Note", before: null, after: `first${hidden}\nsecond` }} />
      </ul>,
    );

    expect(screen.getByText(`Before sql01 After sql${code}01`)).toBeTruthy();
    expect(screen.getByText(`first${code}`)).toBeTruthy();
    expect(document.body.textContent).not.toContain(hidden);
  });
});
