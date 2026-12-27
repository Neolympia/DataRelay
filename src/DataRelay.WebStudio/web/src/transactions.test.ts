import { describe, expect, it } from "vitest";
import type { StationSnapshot, TransactionSnapshot } from "./engine";
import { newNameProblem, parseStation, tagOf, transactionCards, withoutTransaction, withTransaction, type StationFile } from "./transactions";

const running = (name: string, failures = 0): TransactionSnapshot => ({
  name,
  procedureName: `dbo.${name}`,
  runs: 5,
  failures,
  lastOutcome: "Succeeded",
  lastRunAt: null,
  lastDurationMs: null,
  lastErrorMessage: null,
  overclockMs: null,
});

const station = (...transactions: TransactionSnapshot[]): StationSnapshot => ({
  name: "Linea1",
  address: "opc.tcp://10.0.5.12:4840",
  status: "Connected",
  since: "",
  lastConnectionError: null,
  warnings: [],
  transactions,
});

const file: StationFile = {
  name: "Linea1",
  transactions: [
    {
      name: "Load",
      start: { compare: { tag: { address: "Load/Trigger" }, is: "Equal", value: "1" } },
      steps: [{ read: {} }, { execute: { procedureName: "dbo.Load" } }, { execute: { procedureName: "dbo.LoadLog" } }, { write: {} }],
    },
    { name: "Store", start: { event: { tag: {}, is: "RisingEdge" } }, steps: [{ execute: { procedureName: "dbo.Store" } }] },
  ],
};

describe("transactionCards", () => {
  // Each transaction card is read from the file, with its start, procedures
  // and number of steps, and joined by name to the running transaction, if
  // any. Risk: an operator seeing counts of runs and failures against the
  // wrong transaction.
  it("reads each transaction from the file and joins what runs by name", () => {
    const [load, store] = transactionCards(file, station(running("Load", 2)), [], []);

    expect(load).toMatchObject({
      key: "Load",
      start: { tag: "Load/Trigger", kind: "Equal", value: "1", conditions: 1 },
      procedures: ["dbo.Load", "dbo.LoadLog"],
      steps: 4,
    });
    expect(load.live?.failures).toBe(2);
    expect(store.live).toBeNull();
  });

  // Rule: a problem counts on the transaction at its place in the file, a
  // difference on the one at its place or with its name, and Transactions[10]
  // is not Transactions[1]; each card carries its own differences and no
  // other. Risk: a problem or a difference shown on the wrong transaction.
  it("counts problems by place in the file and differences by name", () => {
    const byName = { path: 'Transactions["Load"].Steps[1].Execute.ProcedureName', online: '"dbo.Load"', offline: '"dbo.LoadAll"' };
    const byPlace = { path: "Transactions[1].Start", online: null, offline: "{}" };
    const cards = transactionCards(
      file,
      null,
      [
        { path: "Transactions[1].Start.Event.Tag.Address", code: "", message: "" },
        { path: "Transactions[1].Steps[0].Execute.Inputs", code: "", message: "" },
        { path: "Transactions[10]", code: "", message: "" },
      ],
      [byName, byPlace, { path: 'Transactions["Loader"]', online: "{}", offline: null }],
    );

    expect(cards.map((card) => [card.name, card.problems, card.differs, card.differences])).toEqual([
      ["Load", 0, true, [byName]],
      ["Store", 2, true, [byPlace]],
    ]);
  });

  // Rule: a transaction taken out of the file stays visible, as it was
  // applied, while it still runs. Risk: an operator who cannot see what still
  // runs until the station is applied.
  it("keeps showing a transaction taken out of the file while it still runs, as it was applied", () => {
    const applied: StationFile = {
      transactions: [
        {
          name: "Scrap",
          start: { event: { tag: { address: '"Scrap"' }, is: "RisingEdge" } },
          steps: [{ execute: { procedureName: "dbo.ScrapPiece" } }],
        },
      ],
    };

    const cards = transactionCards(file, station(running("Load"), running("Scrap")), [], [], applied);

    expect(cards.at(-1)).toMatchObject({
      name: "Scrap",
      onlineOnly: true,
      differs: true,
      defined: true,
      start: { tag: '"Scrap"', kind: "RisingEdge" },
      procedures: ["dbo.ScrapPiece"],
    });
  });

  // With no file to read, the cards are the running transactions, their
  // procedures split from the engine's list, and none is claimed to lack a
  // start. Risk: a reader who may not see the file being told that the
  // program is incomplete.
  it("shows only what runs when there is no file to read, without claiming a start is missing", () => {
    const cards = transactionCards(null, station({ ...running("Load"), procedureName: "dbo.Load, dbo.LoadLog" }), [], []);

    expect(cards).toHaveLength(1);
    expect(cards[0]).toMatchObject({ name: "Load", onlineOnly: false, differs: false, defined: false, procedures: ["dbo.Load", "dbo.LoadLog"] });
  });

  // Rule: a card says the transaction's Overclock as the file writes it, and
  // as what runs reports it when there is no file to read; none is null.
  // Tried with 10 and absent in the file, and 20 from what runs alone. Risk:
  // a card that hides a PLC polled every few milliseconds, or shows one
  // that is not.
  it("carries the Overclock from the file, or from what runs without one", () => {
    const [fast, plain] = transactionCards({ transactions: [{ name: "Fast", overclock: 10 }, { name: "Plain" }] }, null, [], []);
    const [alone] = transactionCards(null, station({ ...running("Fast"), overclockMs: 20 }), [], []);

    expect([fast.overclock, plain.overclock, alone.overclock]).toEqual([10, null, 20]);
  });

  // A start made of several conditions is shown by how many conditions it
  // holds, however nested, not by one of its tags. Risk: a card naming a
  // single tag as what starts it when the start depends on several.
  it("counts the conditions of a combined start instead of naming one tag", () => {
    const start = {
      all: [
        { compare: { tag: {}, is: "Equal" as const, value: "1" } },
        { not: { any: [{ event: { tag: {}, is: "Changed" as const } }, { event: { tag: {}, is: "RisingEdge" as const } }] } },
      ],
    };

    const [card] = transactionCards({ transactions: [{ name: "Mix", start }] }, null, [], []);

    expect(card.start).toEqual({ tag: null, kind: null, value: null, conditions: 3 });
  });

  // A start turned round counts its one condition, and names no tag, since
  // the tag starts nothing by itself; one with neither a tag nor a kind yet
  // counts none. Risk: a card that says a tag starts what it holds back, or
  // that calls a start still empty a condition.
  it("counts a condition turned round, and not one still empty", () => {
    const turned = { not: { compare: { tag: { address: "Load/Busy" }, is: "Equal" as const, value: "1" } } };
    const cards = transactionCards(
      {
        transactions: [
          { name: "Turned", start: turned },
          { name: "Empty", start: { compare: { tag: {} } } },
        ],
      },
      null,
      [],
      [],
    );

    expect(cards.map((card) => card.start)).toEqual([
      { tag: null, kind: null, value: null, conditions: 1 },
      { tag: null, kind: null, value: null, conditions: 0 },
    ]);
  });

  // A transaction with a blank name is shown under its place in the file and
  // flagged as unnamed. Risk: a card with no title, or two cards sharing one
  // key.
  it("gives a transaction without a name its place in the file", () => {
    const [card] = transactionCards({ transactions: [{ name: "  " }] }, null, [], []);

    expect(card).toMatchObject({ key: "#1", name: "#1", named: false, start: { tag: null, conditions: 0 }, procedures: [] });
  });
});

describe("tagOf", () => {
  // A tag is shown as the file writes it, without the spaces around it, and an
  // empty or blank address gives nothing. Risk: a card headed by an empty name
  // where it should say the start condition has no tag.
  it("shows a tag's address as the file holds it", () => {
    expect(tagOf(" Line/Trigger ")).toBe("Line/Trigger");
    expect(tagOf("  ")).toBeNull();
    expect(tagOf("")).toBeNull();
    expect(tagOf(undefined)).toBeNull();
  });
});

describe("parseStation", () => {
  // A station file is read as JSON, anything unreadable or absent gives
  // nothing, and a null is read as a missing key. Risk: an exception on a
  // half-typed file, or a block mistaken for another because its key is
  // present with no value.
  it("reads a file, and gives nothing for one that is not JSON", () => {
    expect(parseStation('{ "name": "Linea1" }')?.name).toBe("Linea1");
    expect(parseStation("{ nope")).toBeNull();
    // A null reads as a missing key, since blocks are told apart by which key is there.
    expect(
      parseStation('{ "transactions": [{ "steps": [{ "read": null, "execute": { "procedureName": "dbo.X" } }] }] }')?.transactions?.[0].steps?.[0],
    ).toEqual({
      execute: { procedureName: "dbo.X" },
    });
    expect(parseStation(null)).toBeNull();
  });

  // A null in a list, which the server takes in a draft, keeps its place as
  // an item with nothing in it. Risk: one bad file, saved by a program, that
  // makes the page of its station fail for everybody who opens it.
  it("reads a null in a list as an item with nothing in it", () => {
    const file = parseStation('{ "transactions": [null, { "name": "Load", "steps": [null] }] }');

    expect(file?.transactions?.[0]).toEqual({});
    expect(file?.transactions?.findIndex((transaction) => transaction.name === "Load")).toBe(1);
    expect(transactionCards(file, null, [], []).map((card) => card.name)).toEqual(["#1", "Load"]);
  });
});

describe("newNameProblem", () => {
  // A new transaction's name must hold more than spaces and must not be one
  // the station already has, compared ignoring case and the spaces around
  // it, as the server compares them. Risk: two transactions the server
  // reports as duplicates, or two cards under one key in the page's address.
  it("refuses an empty name and one already taken in any case", () => {
    expect(newNameProblem(file, "")).toBe("required");
    expect(newNameProblem(file, "   ")).toBe("required");
    expect(newNameProblem(file, "Load")).toBe("taken");
    expect(newNameProblem(file, " store ")).toBe("taken");
    expect(newNameProblem(file, "Unload")).toBeNull();
    expect(newNameProblem(null, "Load")).toBeNull();
  });
});

describe("withTransaction", () => {
  // A new transaction goes after the others, trimmed, with no start, no
  // steps and an answer with no tags, the rest of the station untouched.
  // Risk: a transaction added in the middle, moving the places the server's
  // problems name, or a station that loses a field on the way.
  it("adds the skeleton last and keeps the rest", () => {
    const added = withTransaction({ ...file, plc: { opcUa: { endpointUrl: "opc.tcp://10.0.5.12:4840" } } }, " Unload ");

    expect(added.transactions?.map((transaction) => transaction.name)).toEqual(["Load", "Store", "Unload"]);
    expect(added.transactions?.[2]).toEqual({ name: "Unload", steps: [], end: {} });
    expect(added.plc?.opcUa?.endpointUrl).toBe("opc.tcp://10.0.5.12:4840");
    expect(withTransaction({ name: "Empty" }, "First").transactions).toEqual([{ name: "First", steps: [], end: {} }]);
  });
});

describe("withoutTransaction", () => {
  // Removing takes out exactly the transaction at the given place and keeps
  // the others in their order. Risk: deleting a neighbour, or every
  // transaction of the same name.
  it("removes the one at its place", () => {
    const twins: StationFile = { name: "Linea1", transactions: [{ name: "A" }, { name: "B" }, { name: "C" }] };

    expect(withoutTransaction(twins, 1).transactions).toEqual([{ name: "A" }, { name: "C" }]);
    expect(withoutTransaction(twins, 0).transactions).toEqual([{ name: "B" }, { name: "C" }]);
    expect(withoutTransaction(twins, 2).name).toBe("Linea1");
  });
});
