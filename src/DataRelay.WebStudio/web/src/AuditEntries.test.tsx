import { screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import type { AuditFound } from "./audit";
import { AuditEntries } from "./AuditEntries";
import { noFieldPieces } from "./fieldPath";
import { show } from "./testing";

// Written at noon where the test runs, so the day is the same in every time zone.
function written(sequence: number, day: number): AuditFound {
  return {
    intact: true,
    entry: {
      sequence,
      time: new Date(2026, 11, day, 12).toISOString(),
      action: "SignedIn",
      actor: { name: "Mario", via: "password", address: null },
      target: null,
      reason: null,
      changes: null,
      detail: null,
      refers: null,
    },
  };
}

describe("AuditEntries", () => {
  // Rule: the entries stand under the day each was written on, in the log's own order, and a
  // day met again further down gets a title again. Risk: a row that says only the time read
  // as another day's, or entries moved by a changed clock out of the order the chain proves.
  it("puts each entry under its day, in the log's order", () => {
    show(<AuditEntries entries={[written(4, 11), written(3, 11), written(2, 12), written(1, 11)]} pieces={noFieldPieces} />);
    const days = screen.getAllByRole("heading", { level: 4 }).map((heading) => heading.textContent);
    expect(days).toEqual(["December 11, 2026", "December 12, 2026", "December 11, 2026"]);
    const numbers = screen.getAllByRole("list").map((day) =>
      within(day)
        .getAllByText(/No\. \d/)
        .map((who) => who.textContent),
    );
    expect(numbers).toEqual([["Mario · No. 4", "Mario · No. 3"], ["Mario · No. 2"], ["Mario · No. 1"]]);
  });
});
