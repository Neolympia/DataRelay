import { describe, expect, it } from "vitest";
import { describeField, type FieldPieces, namedItem, noFieldPieces } from "./fieldPath";
import { english, translate } from "./i18n/core";
import type { Key } from "./i18n/en";

const inEnglish = (key: Key, values?: Record<string, string | number>) => translate(english, key, values);

const load = {
  name: "Load",
  variables: [{ name: "speed" }],
  steps: [{ read: { tags: [{ address: "a" }, { address: "b" }] } }, { set: { variable: "speed" } }, { execute: { procedureName: "dbo.Load" } }],
};
const station = { name: "Line", transactions: [load] };

describe("describeField", () => {
  // Rule: a path reads in the reader's words - each field under its form's
  // label, an item of a list by its name or else by its place counted from
  // 1, a step with its kind taken from the file - whether the path counts
  // the transaction by place, as the engine does, or names it, as the
  // comparison does (in any case). Tried with an execute's input, the other
  // tag of a READ ALL named in lower case, an array tag's start, a variable,
  // a condition's value and an event's operator. Risk: a finding the reader cannot match to the
  // field on the screen, or a step counted from 0 or under the wrong kind.
  it("names each part of a path as the page shows it", () => {
    const describe = (path: string) => describeField(inEnglish, path, { path: "", node: station });

    expect(describe("Transactions[0].Steps[2].Execute.Inputs[0].Type")).toBe("Transaction Load › Step 3 · EXECUTE › Input 1 › Type");
    expect(describe('Transactions["load"].Steps[0].Read.Tags[1].Address')).toBe("Transaction load › Step 1 · READ ALL › Tag 2 › Address");
    expect(describe("Transactions[0].Steps[0].Read.Tags[0].Start")).toBe("Transaction Load › Step 1 · READ ALL › Tag 1 › From element");
    expect(describe("Transactions[0].Variables[0].Initial")).toBe("Transaction Load › Variable speed › Initial value");
    expect(describe("Transactions[0].Start.All[1].Compare.Value")).toBe("Transaction Load › START › Condition 2 › comparison › Value");
    expect(describe("Transactions[0].Start.Event.Is")).toBe("Transaction Load › START › event › Event");
  });

  // Rule: an item named in a path reads as its name, whatever the name holds, and never as a
  // place in the list or as more of the path. Tried with a transaction called "1", first of
  // two, with one that closes the bracket and goes on as a path, and with a backslash. Risk:
  // whoever approves a change reading it on another transaction, or on another field.
  it("reads a name as a name", () => {
    const describe = (name: string) =>
      describeField(inEnglish, `Transactions${namedItem(name)}.Overclock`, { path: "", node: { transactions: [{ name: "Load" }, { name }] } });

    for (const name of ["1", 'A"].Start', "A\\"]) {
      expect(describe(name)).toBe(`Transaction ${name} › Overclock`);
    }
  });

  // Rule: a member named as something every object answers to is shown by its
  // name, like any other the page has no words for. Risk: a section or a
  // transaction so named taking the audit page away from whoever reads it.
  it("shows a member named like an object's own by its name", () => {
    expect(describeField(inEnglish, "Plc.A.constructor", { path: "", node: undefined })).toContain("constructor");
    expect(describeField(inEnglish, 'Transactions["a"].toString["b"]', { path: "", node: station })).toContain("toString b");
  });

  // Rule: without the file - a transaction gone from it, a refusal - a path
  // still reads in words: items counted from 1 and a step's kind taken from
  // the path itself. Risk: a finding about a transaction no longer in the
  // file losing its field.
  it("reads a path without the file", () => {
    expect(describeField(inEnglish, "Transactions[3].Steps[0].Write.FromPacket", { path: "", node: null })).toBe(
      "Transaction 4 › Step 1 · WRITE › From packet",
    );
  });

  // Rule: a piece's section and the fields of a protocol's section are named
  // by the labels the catalog gives for their paths, as text keys or as
  // they come; a parameter's type by the label the station's provider
  // gives, and as just a type without one. Tried with a protocol's section
  // and its address, a provider's section, and an input's and an output's
  // type with and without the provider's label. Risk: a finding naming
  // "OpcUa" or "EndpointUrl" as the file writes them, or a type in another
  // database's words.
  it("names the pieces' sections and a parameter's type in the pieces' words", () => {
    const pieces: FieldPieces = {
      sections: { "Plc.OpcUa": "piece.opcUa", "Plc.OpcUa.EndpointUrl": "piece.opcUa.endpointUrl", "Database.Other": "Other database" },
      parameterType: "piece.sqlServer.parameterType",
    };
    const describe = (path: string, given = pieces) => describeField(inEnglish, path, { path: "", node: station }, "", given);

    expect(describe("Plc.OpcUa.EndpointUrl")).toBe("PLC › OPC UA › PLC address");
    expect(describe("Database.Other")).toBe("Database › Other database");
    expect(describe("Transactions[0].Steps[2].Execute.Outputs[0].Type")).toBe("Transaction Load › Step 3 · EXECUTE › Output 1 › SQL type");
    expect(describe("Transactions[0].Steps[2].Execute.Inputs[0].Type", { ...pieces, parameterType: "Other type" })).toBe(
      "Transaction Load › Step 3 · EXECUTE › Input 1 › Other type",
    );
    expect(describe("Plc.OpcUa.EndpointUrl", noFieldPieces)).toBe("PLC › OpcUa › EndpointUrl");
  });

  // Rule: what lies within the prefix the reader is already in is left out,
  // and a path that is the prefix itself says nothing; a base names the
  // steps from the part of the file it points at. Tried from the station,
  // the transaction, a step's line and the variables' line. Risk: a line
  // repeating the step it is under, or a finding naming the wrong step.
  it("leaves out where the reader already is", () => {
    const path = "Transactions[0].Steps[2].Execute.Inputs[0].Type";
    const base = { path: "Transactions[0]", node: load };

    expect(describeField(inEnglish, path, base)).toBe("Step 3 · EXECUTE › Input 1 › Type");
    expect(describeField(inEnglish, path, base, "Transactions[0].Steps[2]")).toBe("Input 1 › Type");
    expect(describeField(inEnglish, "Transactions[0].Steps[2].Execute", base, "Transactions[0].Steps[2]")).toBe("");
    expect(describeField(inEnglish, "Transactions[0].Variables[0].Name", base, "Transactions[0].Variables")).toBe("Variable speed › Name");
  });

  // Rule: a field the page has no word for is shown by its name in the
  // file, a path it cannot read is shown as written, and the whole file
  // ("$", as the comparison writes it) has words of its own. Risk: a
  // finding whose field disappears, or a page that breaks on a path the
  // server writes differently tomorrow.
  it("shows what it cannot name as written", () => {
    const describe = (path: string) => describeField(inEnglish, path, { path: "", node: station });

    expect(describe("Transactions[0].StartDelay")).toBe("Transaction Load › StartDelay");
    expect(describe("Transactions[0")).toBe("Transactions[0");
    expect(describe("$")).toBe("Whole file");
  });
});
