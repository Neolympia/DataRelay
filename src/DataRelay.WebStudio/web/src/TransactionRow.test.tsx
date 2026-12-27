import { screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { show } from "./testing";
import type { TransactionCard } from "./transactions";
import { TransactionRow } from "./TransactionRow";

function card(key: string, changes: Partial<TransactionCard>): TransactionCard {
  return {
    key,
    name: key,
    named: true,
    defined: true,
    start: { tag: null, kind: null, value: null, conditions: 0 },
    overclock: null,
    procedures: [],
    steps: 0,
    live: null,
    problems: 0,
    differs: false,
    differences: [],
    onlineOnly: false,
    ...changes,
  };
}

const live = { procedureName: "", runs: 4, failures: 1, lastRunAt: null, lastDurationMs: null, lastErrorMessage: null, overclockMs: null };

function rows(cards: TransactionCard[]) {
  show(
    <table>
      <tbody>
        {cards.map((each) => (
          <TransactionRow key={each.key} card={each} onOpen={() => {}} onCompare={() => {}} />
        ))}
      </tbody>
    </table>,
  );
}

describe("TransactionRow", () => {
  // Each transaction's row is opened by a button named after the transaction alone,
  // and says each of its marks in words beside it: how its last run ended, that it is
  // not running, that it has problems or differs from what runs. Risk: a state told
  // by a coloured mark alone, which a reader who cannot see the colour, or the page,
  // never learns; or a row whose button is named by its marks and found by nobody.
  it("is opened by its name and says each mark in words", () => {
    rows([card("Load", { live: { ...live, name: "Load", lastOutcome: "Failed" }, problems: 2 }), card("Unload", { differs: true }), card("Idle", {})]);

    const load = screen.getByRole("row", { name: /Load/ });
    expect(within(load).getByRole("button", { name: "Load" })).toBeTruthy();
    expect(within(load).getByText("failed")).toBeTruthy();
    expect(within(load).getByText("2 errors in the file")).toBeTruthy();
    expect(within(screen.getByRole("row", { name: /^Unload/ })).getByText("Changes not applied")).toBeTruthy();
    expect(within(screen.getByRole("row", { name: /^Idle/ })).getByText("Not running")).toBeTruthy();
  });

  // Rule: a start whose one condition is turned round is counted, and only a
  // transaction with nothing to start it is said to have no start. Risk: a
  // transaction that runs on the plant read as one that never starts.
  it("does not take a start turned round for a missing one", () => {
    const one = { tag: null, kind: null, value: null, conditions: 1 };
    rows([card("Turned", { start: one }), card("Empty", {})]);

    expect(within(screen.getByRole("row", { name: /^Turned/ })).getByText("1 condition")).toBeTruthy();
    expect(within(screen.getByRole("row", { name: /^Empty/ })).getByText("no start condition yet")).toBeTruthy();
  });
});
