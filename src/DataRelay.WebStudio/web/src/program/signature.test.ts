import { describe, expect, it } from "vitest";
import { type SignatureParameter, withSignature } from "./signature";

const id: SignatureParameter = { name: "Id", type: "int", supported: true, output: false };
const code: SignatureParameter = { name: "Code", type: "nvarchar(20)", supported: true, output: false };
const result: SignatureParameter = { name: "Result", type: "decimal(10,2)", supported: true, output: true };

describe("filling an execute block from its procedure's signature", () => {
  // Rule: a parameter the block already has keeps its datum, value or packet
  // and takes the procedure's spelling, type and direction, matched whatever
  // the case; the parameters come in the procedure's order. Tried with "ID"
  // from a datum written as int16, "code" with a fixed value, and an output
  // to a datum, declared in another order.
  // Risk: re-reading a signature that wipes the links a person made, or
  // keeps a type the procedure no longer has.
  it("keeps what a parameter was linked to and takes the procedure's type", () => {
    const filled = withSignature(
      {
        procedureName: "dbo.Fill",
        timeoutMs: 500,
        inputs: [
          { parameter: "code", type: "nvarchar(5)", value: "A1" },
          { parameter: "ID", type: "smallint", from: "Piece" },
        ],
        outputs: [{ parameter: "Result", type: "int", to: "Outcome" }],
      },
      [id, code, result],
    );

    expect(filled.execute).toEqual({
      procedureName: "dbo.Fill",
      timeoutMs: 500,
      inputs: [
        { parameter: "Id", type: "int", from: "Piece" },
        { parameter: "Code", type: "nvarchar(20)", value: "A1" },
      ],
      outputs: [{ parameter: "Result", type: "decimal(10,2)", to: "Outcome" }],
    });
    expect(filled.lost).toEqual([]);
  });

  // Rule: a parameter the block does not have yet comes in empty, as a new
  // row would: an input to an unnamed datum, an output to an unnamed datum.
  // Tried with an empty block and a block with no lists at all.
  // Risk: a new parameter filled with a guess the person never chose.
  it("brings new parameters in empty", () => {
    expect(withSignature({}, [id, result]).execute).toEqual({
      inputs: [{ parameter: "Id", type: "int", from: "" }],
      outputs: [{ parameter: "Result", type: "decimal(10,2)", to: "" }],
    });
  });

  // Rule: a parameter the procedure no longer has leaves the block, and is
  // reported as lost only when it was linked to something: a datum, a
  // fixed value (an empty one included), a packet, a target datum or
  // packet. Tried with one of each, and with rows nobody filled in.
  // Risk: a link dropped without the page asking first, or a question
  // asked about rows that held nothing.
  it("drops what the procedure no longer has and reports the links lost", () => {
    const filled = withSignature(
      {
        inputs: [
          { parameter: "Old", from: "Piece" },
          { parameter: "Blank", value: "" },
          { parameter: "Whole", fromPacket: "Reads" },
          { parameter: "Unfilled", from: "" },
        ],
        outputs: [
          { parameter: "Gone", to: "Outcome" },
          { parameter: "Packed", toPacket: "Answer" },
          { parameter: "Empty", to: "" },
        ],
      },
      [id],
    );

    expect(filled.execute.inputs).toEqual([{ parameter: "Id", type: "int", from: "" }]);
    expect(filled.execute.outputs).toEqual([]);
    expect(filled.lost).toEqual(["Old", "Blank", "Whole", "Gone", "Packed"]);
  });

  // Rule: a parameter that changes direction starts empty on its new side,
  // and its old link counts as lost; one that was not linked is not. Tried
  // with a linked input that became an output and an unlinked output that
  // became an input.
  // Risk: a datum to read from silently turned into a datum to write to.
  it("moves a parameter that changes direction, empty", () => {
    const filled = withSignature({ inputs: [{ parameter: "Result", from: "Piece" }], outputs: [{ parameter: "Id", to: "" }] }, [id, result]);

    expect(filled.execute.inputs).toEqual([{ parameter: "Id", type: "int", from: "" }]);
    expect(filled.execute.outputs).toEqual([{ parameter: "Result", type: "decimal(10,2)", to: "" }]);
    expect(filled.lost).toEqual(["Result"]);
  });

  // Rule: a parameter whose type the engine cannot pass still comes in, with
  // the type as SQL Server names it, and is reported. Tried with a
  // uniqueidentifier and a user-defined type.
  // Risk: a parameter left out in silence, so the procedure fails later for
  // a reason nobody was shown.
  it("brings in and reports a type the engine cannot pass", () => {
    const key: SignatureParameter = { name: "Key", type: "uniqueidentifier", supported: false, output: false };
    const recipe: SignatureParameter = { name: "Recipe", type: "dbo.RecipeCode", supported: false, output: true };

    const filled = withSignature({}, [id, key, recipe]);

    expect(filled.execute.inputs?.map((input) => input.type)).toEqual(["int", "uniqueidentifier"]);
    expect(filled.execute.outputs?.map((output) => output.type)).toEqual(["dbo.RecipeCode"]);
    expect(filled.unsupported).toEqual([key, recipe]);
  });

  // Rule: of two rows that name one parameter, whatever the case, the first
  // is kept and the second goes, reported as lost when linked.
  // Risk: two rows for one parameter after the fill, which the server
  // refuses, or the second link dropped without a question.
  it("keeps the first of two rows for one parameter", () => {
    const filled = withSignature(
      {
        inputs: [
          { parameter: "Id", from: "First" },
          { parameter: "id", from: "Second" },
        ],
      },
      [id],
    );

    expect(filled.execute.inputs).toEqual([{ parameter: "Id", type: "int", from: "First" }]);
    expect(filled.lost).toEqual(["id"]);
  });

  // Rule: filling makes a new block and leaves the one it came from as it
  // was. Risk: the saved program changed in place, so the page sees nothing
  // to save.
  it("leaves the block it came from", () => {
    const execute = { inputs: [{ parameter: "Id", from: "Piece" }] };
    const before = JSON.stringify(execute);

    withSignature(execute, [id, result]);

    expect(JSON.stringify(execute)).toBe(before);
  });
});
