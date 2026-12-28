import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Comparison } from "./Comparison";
import { show } from "./testing";

describe("Comparison", () => {
  // Rule: the field a difference is about is shown with the characters nobody sees written
  // as their codes, its path included. Tried with two transactions whose names differ by a
  // space of no width. Risk: a second person approving a change to a transaction other than
  // the one they read.
  it("tells apart two transactions that look the same", () => {
    const like = `Load${String.fromCharCode(0x200b)}`;
    show(
      <Comparison
        labelledBy="title"
        sides={{ before: "Online", after: "Saved" }}
        differences={["Load", like].map((name) => ({ path: `Transactions["${name}"].Overclock`, before: "5", after: "10" }))}
        same=""
        station={{ transactions: [{ name: "Load" }, { name: like }] }}
      />,
    );

    const cells = screen.getAllByText(/Transaction Load/);
    expect(cells.map((cell) => cell.textContent)).toEqual(["Transaction Load › Overclock", "Transaction Load\\u200B › Overclock"]);
    expect(cells[1].title).toBe('Transactions["Load\\u200B"].Overclock');
  });
});
