import { describe, expect, it } from "vitest";
import { dataAbove, executeByName, writeByName } from "./link";
import type { Program } from "./model";

// A controller whose members follow a dot.
const lastMember = (address: string) => address.slice(address.lastIndexOf(".") + 1);

const program: Program = {
  variables: [{ name: "Count", type: "Int" }],
  steps: [
    { read: { name: "Piece", tags: [{ as: "Lot" }, { as: "lot" }, { as: "Weight" }] } },
    {
      execute: {
        procedureName: "dbo.Book",
        outputs: [
          { parameter: "Result", to: "Result" },
          { parameter: "Rows", toPacket: "Rows" },
        ],
      },
    },
    { execute: { procedureName: "dbo.Next", outputs: [{ parameter: "Own", to: "Own" }] } },
    { read: { tags: [{ as: "Later" }] } },
  ],
};

describe("the data a block can use", () => {
  // Rule: a block sees every local variable, wherever it is declared, and
  // what the reads and procedures above it name, never its own outputs or
  // anything below; names match whatever the case, and the first spelling
  // keeps the name. A read's name is a packet of its data, a procedure's
  // packet has no known keys. Tried at the third step with a variable, two
  // reads of "Lot" and "lot", an output, a packet output, the step's own
  // output and a read below.
  // Risk: linking a datum the engine refuses, because it comes later or
  // from the block itself.
  it("holds the variables and what the blocks above name", () => {
    const above = dataAbove(program, 2);

    expect([...above.data.values()]).toEqual([
      { name: "Count", variable: true },
      { name: "Lot", variable: false },
      { name: "Weight", variable: false },
      { name: "Result", variable: false },
    ]);
    expect([...above.packets]).toEqual([
      ["piece", ["Lot", "lot", "Weight"]],
      ["rows", null],
    ]);
  });
});

describe("linking an execute block by name", () => {
  // Rule: an input takes the datum named as its parameter, whatever the
  // case and in the datum's spelling; one linked to a value or another
  // datum is linked again and named among the changed; one already on that
  // datum, one with no datum of its name and one taking a packet keep what
  // they had. Tried with "lot" empty, "Weight" with a fixed value, "count"
  // already on "COUNT", "Code" with no datum, "Result" (a datum above) from
  // a packet.
  // Risk: a link the person made dropped without asking, or a packet
  // turned into one datum.
  it("links each input to the datum of its name", () => {
    const linked = executeByName(
      {
        inputs: [
          { parameter: "lot", from: "" },
          { parameter: "Weight", value: "0" },
          { parameter: "count", from: "COUNT" },
          { parameter: "Code", value: "A1" },
          { parameter: "Result", fromPacket: "Piece" },
        ],
      },
      dataAbove(program, 2),
    );

    expect(linked.block.inputs).toEqual([
      { parameter: "lot", from: "Lot" },
      { parameter: "Weight", from: "Weight" },
      { parameter: "count", from: "COUNT" },
      { parameter: "Code", value: "A1" },
      { parameter: "Result", fromPacket: "Piece" },
    ]);
    expect(linked.changed).toEqual(["Weight"]);
    expect([linked.linked, linked.toLink]).toEqual([5, 0]);
  });

  // Rule: an output gives its value to a datum of its parameter's name, or
  // to the variable so named in the variable's spelling; one going to
  // another name is linked again and named among the changed; one going to
  // a packet, and one whose name a block above already took, keep what
  // they had, and an output left empty counts as still to link. Tried with
  // "Total" empty, "count" empty with variable "Count", "Status" going to
  // "Outcome", "Rows" to a packet, "Lot" empty with "Lot" read above.
  // Risk: an output linked to a name the engine refuses as already taken,
  // or a packet output dropped.
  it("gives each output to a datum of its name", () => {
    const linked = executeByName(
      {
        outputs: [
          { parameter: "Total", to: "" },
          { parameter: "count" },
          { parameter: "Status", to: "Outcome" },
          { parameter: "Rows", toPacket: "Rows" },
          { parameter: "Lot", to: "" },
        ],
      },
      dataAbove(program, 2),
    );

    expect(linked.block.outputs).toEqual([
      { parameter: "Total", to: "Total" },
      { parameter: "count", to: "Count" },
      { parameter: "Status", to: "Status" },
      { parameter: "Rows", toPacket: "Rows" },
      { parameter: "Lot", to: "" },
    ]);
    expect(linked.changed).toEqual(["Status"]);
    expect([linked.linked, linked.toLink]).toEqual([4, 1]);
  });
});

describe("linking a write block by name", () => {
  // Rule: a tag takes the datum named as the last member of its address,
  // whatever the case; one with a fixed value is linked again and named
  // among the changed, by its address; one with no datum of its name keeps
  // what it had and, if empty, counts as still to link. Tried with
  // DB_Out.lot empty, DB_Out.Weight with a value, DB_Out.Code
  // empty with no datum.
  // Risk: a tag linked to a datum of another name, or a fixed value
  // replaced without asking.
  it("links each tag to the datum of its last member", () => {
    const linked = writeByName(
      {
        tags: [
          { address: "DB_Out.lot", from: "" },
          { address: "DB_Out.Weight", value: "1" },
          { address: "DB_Out.Code", from: "" },
        ],
      },
      dataAbove(program, 2),
      lastMember,
    );

    expect(linked.block.tags?.map((tag) => tag.from ?? tag.value)).toEqual(["Lot", "Weight", ""]);
    expect(linked.changed).toEqual(["DB_Out.Weight"]);
    expect([linked.linked, linked.toLink, linked.unknownKeys]).toEqual([2, 1, null]);
  });

  // Rule: writing from a read's packet, a tag takes the key of its last
  // member's name, in the key's spelling, and not a datum outside the
  // packet; from a procedure's packet, whose keys are known only as the
  // run goes, nothing is linked and unknownKeys names the packet. Tried with
  // packet "Piece" (Lot, Weight) for tags Lot and Result, and packet
  // "Rows".
  // Risk: a key guessed for a packet that may not hold it, or a datum
  // outside the packet taken as one of its keys.
  it("links each tag to a key of the packet it writes from", () => {
    const tags = [{ address: "DB_Out.LOT" }, { address: "DB_Out.Result" }];
    const fromRead = writeByName({ fromPacket: "piece", tags }, dataAbove(program, 2), lastMember);
    const fromProcedure = writeByName({ fromPacket: "Rows", tags }, dataAbove(program, 2), lastMember);

    expect(fromRead.block.tags?.map((tag) => tag.from)).toEqual(["Lot", undefined]);
    expect(fromRead.unknownKeys).toBeNull();
    expect(fromProcedure.block.tags).toEqual(tags);
    expect([fromProcedure.linked, fromProcedure.unknownKeys]).toEqual([0, "Rows"]);
  });
});
