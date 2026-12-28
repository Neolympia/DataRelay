import { describe, expect, it } from "vitest";
import page from "./page.js";
import all from "./samples/all.deps.scl?raw";
import instanceAlone from "./samples/Instance.none.db?raw";
import mixed from "./samples/Mixed.none.db?raw";
import ofType from "./samples/OfType.deps.db?raw";
import rich from "./samples/Rich.deps.db?raw";
import richAlone from "./samples/Rich.none.db?raw";
import standard from "./samples/Standard.none.db?raw";
import type { ImportedRow, ImportFile, ImportOptions } from "../../DataRelay.Engine/Pieces/ControllerPage";

// The types the catalog lists for a Siemens controller (SiemensTypes).
const types = [
  "Bool",
  "Byte",
  "Word",
  "DWord",
  "LWord",
  "SInt",
  "USInt",
  "Int",
  "UInt",
  "DInt",
  "UDInt",
  "LInt",
  "ULInt",
  "Real",
  "LReal",
  "Char",
  "WChar",
  "String",
  "WString",
  "Date",
  "TimeOfDay",
  "Time",
  "DateAndTime",
  "Dtl",
];

if (page.import === null) {
  throw new Error("The Siemens controller's script has no import.");
}
const importer = page.import;

const readSource = (text: string) => importer.read(text, types);

// The samples are files TIA Portal V20 generated from compiled blocks, kept
// byte for byte: BOM, CR LF and all.
function read(text: string): ImportFile {
  const source = readSource(text);
  if ("unreadableAt" in source) {
    throw new Error(`Unreadable at line ${source.unreadableAt}`);
  }
  return source;
}

// The most elements of an array a protocol carries, as the catalog may give it.
const carried = 65535;

// As many tags as a transaction may name.
const maxTags = 4096;

const leaves = (source: ImportFile, blocks: string[], options: Partial<ImportOptions> = {}) =>
  source.rows(blocks, {
    writing: false,
    limit: maxTags,
    mostElements: carried,
    ...options,
  });

function rowsOf(text: string, block: string, writing = false, mostElements: number | null = carried) {
  return leaves(read(text), [block], { writing, mostElements });
}

const nodeOf = ({ address, type, maxLength, elements }: ImportedRow) =>
  elements === undefined ? { address, type, maxLength } : { address, type, maxLength, elements };

const rowNamed = (found: ReturnType<typeof rowsOf>, name: string) => {
  const row = found.rows.find((each) => each.name === name);
  return row === undefined ? undefined : nodeOf(row);
};

describe("a data block of a TIA source", () => {
  // Rule: the file TIA writes, which starts with a byte order mark and ends
  // its lines with CR LF, is read like any text. Tried with a sample that
  // still holds both. Risk: a reader only ever tried on a clean copy, which
  // refuses every real file at its first character.
  it("reads a file with TIA's byte order mark and line ends", () => {
    expect(rich.charCodeAt(0)).toBe(0xfeff);
    expect(rich).toContain("\r\n");
    expect(read(rich).parts).toEqual(["Rich"]);
  });

  // Rule: a member gives a row named from the data block down, with the
  // address the PLC gives it, its type and its declared
  // length; members of structures and of types follow a dot, and a name that
  // needs quotes keeps them in the address alone. Tried with simple members,
  // a nested structure, a member of a type held in the file, a name with a
  // space and one with a dot. Risk: rows that look right and name nothing on
  // the PLC.
  it("gives every member its name, address, type and length", () => {
    const found = rowsOf(rich, "Rich");
    expect(rowNamed(found, "Rich.Plain")).toEqual({
      address: "Rich.Plain",
      type: "Int",
      maxLength: null,
    });
    expect(rowNamed(found, "Rich.Text")).toEqual({
      address: "Rich.Text",
      type: "String",
      maxLength: 8,
    });
    expect(rowNamed(found, "Rich.Outer.Inner.Flag")).toEqual({
      address: "Rich.Outer.Inner.Flag",
      type: "Bool",
      maxLength: null,
    });
    expect(rowNamed(found, "Rich.Recipe.Label")).toEqual({
      address: "Rich.Recipe.Label",
      type: "String",
      maxLength: 20,
    });
    expect(rowNamed(found, "Rich.With Space")?.address).toBe('Rich."With Space"');
    expect(rowNamed(found, "Rich.With.Dot")?.address).toBe('Rich."With.Dot"');
  });

  // Rule: comments, attributes, initial values and a block's start values
  // add no member and change none. Tried with the sample's `Fake : Int`
  // in a comment on a member and in the block's comment, a title holding a
  // semicolon, an initial text holding `;` and `//`, and start values after
  // BEGIN. Risk: a row for a member that does not exist, or a file refused
  // for what its comments say.
  it("reads no member out of comments, attributes or values", () => {
    const found = rowsOf(rich, "Rich");
    expect(found.rows.some((row) => row.name.includes("Fake"))).toBe(false);
    expect(rowNamed(found, "Rich.WithInit")?.type).toBe("DInt");
    expect(rowNamed(found, "Rich.Quote")?.maxLength).toBe(254);
    expect(found.rows.filter((row) => row.name === "Rich.Plain")).toHaveLength(1);
  });

  // Rule: an initial value ends at its member's semicolon, whatever it holds,
  // and the next member still gives its row. Tried with a text holding `;`
  // and `//`, a list of values in an array and a number. Risk: a hand-written
  // source losing the members after its first initial value.
  it("passes over a member's initial value", () => {
    const written = rowsOf(
      `DATA_BLOCK "W" VAR A : String := 'a;b // c'; L : Array[0..1] of Int := [1, 2]; N : Int := 7; Z : Bool; END_VAR BEGIN END_DATA_BLOCK`,
      "W",
    );
    expect(written.rows.map((row) => row.name)).toEqual(["W.A", "W.L", "W.N", "W.Z"]);
  });

  // Rule: a STRING or WSTRING declared without a length has the 254 TIA gives
  // it, and one with a length has that. Tried with String, WString and
  // WString[12]. Risk: a row that asks for a length the file already gives, or
  // guesses one other than TIA's.
  it("gives a text without a length the one TIA gives it", () => {
    const found = rowsOf(rich, "Rich");
    expect(rowNamed(found, "Rich.Quote")).toMatchObject({
      type: "String",
      maxLength: 254,
    });
    expect(rowNamed(found, "Rich.NoLength")).toMatchObject({
      type: "WString",
      maxLength: 254,
    });
    expect(rowNamed(found, "Rich.Wide")).toMatchObject({
      type: "WString",
      maxLength: 12,
    });
  });

  // Rule: a TIA type spelled the long or the short way maps to the name a
  // transaction gives it. Tried with Date_And_Time and Time_Of_Day from a
  // generated file, DTL, and DT and TOD from one written by hand, in another
  // case. Risk: a type the server refuses at saving for its spelling alone.
  it("maps TIA's spellings of a type to the transaction's", () => {
    const found = rowsOf(rich, "Rich");
    expect(rowNamed(found, "Rich.ADt")?.type).toBe("DateAndTime");
    expect(rowNamed(found, "Rich.ATod")?.type).toBe("TimeOfDay");
    expect(rowNamed(found, "Rich.ADtl")?.type).toBe("Dtl");
    const written = rowsOf('data_block "W" var A : dt; B : tod; end_var begin end_data_block', "W");
    expect(written.rows.map((row) => row.type)).toEqual(["DateAndTime", "TimeOfDay"]);
  });

  // Rule: an array that one tag cannot hold gives one row per element,
  // numbered from 0 in its name and its address whatever bounds it declares,
  // at every dimension and through arrays of structures and of types. Tried
  // with Array[0..1, 1..2] of Int, an array of structures, an array of a
  // type, and Array[1..65536] of Int. Risk: every element shifted by one,
  // since an S7-1500 numbers from 0 and refuses "Ints"[3] of an Array[1..3].
  it("gives an array no tag holds one row per element, numbered from 0", () => {
    const found = rowsOf(rich, "Rich");
    const under = (prefix: string) => found.rows.filter((row) => row.name.startsWith(prefix)).map((row) => row.name);
    expect(under("Rich.Grid")).toEqual(["Rich.Grid[0,0]", "Rich.Grid[0,1]", "Rich.Grid[1,0]", "Rich.Grid[1,1]"]);
    expect(rowNamed(found, "Rich.Grid[1,1]")).toEqual({
      address: "Rich.Grid[1,1]",
      type: "Int",
      maxLength: null,
    });
    expect(rowNamed(found, "Rich.Structs[1].B")?.address).toBe("Rich.Structs[1].B");
    expect(rowNamed(found, "Rich.Lines[0].Recipe.Speed")?.type).toBe("Real");
    const long = leaves(read('DATA_BLOCK "W" VAR A : Array[1..65536] of Int; END_VAR BEGIN END_DATA_BLOCK'), ["W"], {
      limit: 2,
    });
    expect(long.rows.map((row) => row.address)).toEqual(["W.A[0]", "W.A[1]"]);
  });

  // Rule: an array of one dimension of a type DataRelay knows, of at most
  // the elements the station's protocol carries, is one row of its type, its
  // declared text length and its number of elements, as when browsing,
  // through structures and types too; with no protocol known, it gives one
  // row per element. Tried with 65 535 on Array[1..3] and
  // Array[-2..1] of Int, Array[0..15] of Byte, Array[0..1] of String[8], an
  // Array[1..2] of Int inside a type, and Array[1..65535] of DTL, and with
  // none on Array[1..3] of Int. Risk: sixteen rows where a block of bytes was
  // meant, a count off by one, a text array without its length, or one row
  // the protocol cannot carry.
  it("keeps an array one tag holds as one row", () => {
    const found = rowsOf(rich, "Rich");
    expect(rowNamed(found, "Rich.Ints")).toEqual({
      address: "Rich.Ints",
      type: "Int",
      maxLength: null,
      elements: 3,
    });
    expect(rowNamed(found, "Rich.ANeg")).toMatchObject({
      type: "Int",
      elements: 4,
    });
    expect(rowNamed(found, "Rich.Bytes")).toEqual({
      address: "Rich.Bytes",
      type: "Byte",
      maxLength: null,
      elements: 16,
    });
    expect(rowNamed(found, "Rich.Strings")).toEqual({
      address: "Rich.Strings",
      type: "String",
      maxLength: 8,
      elements: 2,
    });
    expect(rowNamed(found, "Rich.Lines[1].Steps")).toEqual({
      address: "Rich.Lines[1].Steps",
      type: "Int",
      maxLength: null,
      elements: 2,
    });
    const longest = rowsOf('DATA_BLOCK "W" VAR A : Array[1..65535] of DTL; END_VAR BEGIN END_DATA_BLOCK', "W");
    expect(longest.rows.map(nodeOf)).toEqual([{ address: "W.A", type: "Dtl", maxLength: null, elements: 65535 }]);
    const unknown = rowsOf('DATA_BLOCK "W" VAR A : Array[1..3] of Int; END_VAR BEGIN END_DATA_BLOCK', "W", false, null);
    expect(unknown.rows.map((row) => row.name)).toEqual(["W.A[0]", "W.A[1]", "W.A[2]"]);
  });

  // Rule: an address holds the block and member names as the PLC quotes them and
  // no namespace, which the engine adds. Tried on a member of a standard block.
  // Risk: rows the server refuses at saving, as it takes only this form.
  it("writes addresses without a namespace", () => {
    const found = leaves(read(standard), ["Standard"]);
    expect(found.rows.map((row) => row.address)).toEqual(["Standard.First", "Standard.Second"]);
  });

  // Rule: a data block's members are found however TIA declares them: under
  // STRUCT in a block with standard access, under VAR and under VAR RETAIN
  // in a block with optimized access. Tried with one sample of each. Risk: a
  // block that gives no rows for the way it was declared.
  it("reads the members of every kind of declaration", () => {
    expect(rowsOf(standard, "Standard").rows.map((row) => row.name)).toEqual(["Standard.First", "Standard.Second"]);
    expect(rowsOf(mixed, "Mixed").rows.map((row) => row.name)).toEqual(["Mixed.Kept", "Mixed.Own", "Mixed.Free"]);
  });

  // Rule: a data block of a type or an instance of a function block has the
  // members of that definition under its own name, and never a function
  // block's VAR_TEMP or constants; what a VAR_IN_OUT holds counts as out of
  // reach, since an instance holds a pointer there. Tried with the samples
  // OfType and Instance, and with a written block having each section.
  // Risk: an empty import for the most common kind of block on a machine.
  it("takes the members of a block's type or function block", () => {
    expect(rowsOf(ofType, "OfType").rows.map((row) => row.name)).toEqual(["OfType.Speed", "OfType.Label"]);
    const instance = rowsOf(all, "Instance");
    expect(instance.rows.map((row) => row.name)).toEqual(["Instance.Go", "Instance.Count", "Instance.Inner.Seen"]);
    expect(instance.unknownTypes).toEqual(["IEC_TIMER"]);
    const written = rowsOf(
      `FUNCTION_BLOCK "F"
       VAR_INPUT In : Int; END_VAR
       VAR_IN_OUT Both : Int; END_VAR
       VAR_TEMP Temp : Int; END_VAR
       VAR CONSTANT Fixed : Int := 1; END_VAR
       BEGIN
         #Temp := 'it';
       END_FUNCTION_BLOCK
       DATA_BLOCK "I" "F" BEGIN END_DATA_BLOCK`,
      "I",
    );
    expect(written.rows.map((row) => row.name)).toEqual(["I.In"]);
    expect(written.hidden).toBe(1);
  });

  // Rule: a source holding many blocks gives the rows of the blocks asked
  // for; functions and code are passed over, whatever they hold. Tried with
  // the sample of every block, with its function block and types, and with a
  // function whose code has an apostrophe and a title with one. Risk: a
  // whole project's file refused for its code, or rows of the wrong block.
  it("gives only the blocks asked for and passes over code", () => {
    const source = read(all);
    expect(source.parts).toEqual(["ReadOnlyBlock", "Mixed", "OfType", "Instance", "Standard", "Rich"]);
    expect(leaves(source, ["ReadOnlyBlock", "Mixed"]).rows.map((row) => row.name)).toEqual(["ReadOnlyBlock.Value", "Mixed.Kept", "Mixed.Own", "Mixed.Free"]);
    const withCode = read(`FUNCTION "C" : Void
      TITLE = it's a title
      BEGIN
        // it's code
      END_FUNCTION
      DATA_BLOCK "D"
      TITLE = it's a title
      VAR A : Int; END_VAR
      BEGIN
      END_DATA_BLOCK`);
    expect(leaves(withCode, ["D"]).rows.map((row) => row.name)).toEqual(["D.A"]);
  });
});

describe("what a TIA source leaves out", () => {
  // Rule: a member marked not accessible from outside gives no row and is
  // counted once, with everything under it; a member only hidden from TIA's
  // lists keeps its row. Tried with Hidden, which has both marks, a written
  // member with ExternalVisible alone and a structure not accessible.
  // Risk: rows every run fails on, while the import says nothing.
  it("counts the members out of any client's reach", () => {
    expect(rowNamed(rowsOf(rich, "Rich"), "Rich.Hidden")).toBeUndefined();
    expect(rowsOf(rich, "Rich").hidden).toBe(1);
    const written = rowsOf(
      `DATA_BLOCK "W" VAR
         Seen { ExternalVisible := 'False' } : Int;
         Gone { ExternalAccessible := 'False' } : Struct A : Int; B : Int; END_STRUCT;
       END_VAR BEGIN END_DATA_BLOCK`,
      "W",
    );
    expect(written.rows.map((row) => row.name)).toEqual(["W.Seen"]);
    expect(written.hidden).toBe(1);
  });

  // Rule: a member a client may only read stays in a table that reads and is
  // counted out of one that writes, also when the mark is on a structure
  // above it. Tried with ReadOnly from the sample and a written structure.
  // Risk: a WRITE block the PLC refuses at the first run.
  it("keeps read-only members out of a table that writes", () => {
    expect(rowNamed(rowsOf(rich, "Rich"), "Rich.ReadOnly")?.type).toBe("Bool");
    expect(rowNamed(rowsOf(rich, "Rich", true), "Rich.ReadOnly")).toBeUndefined();
    expect(rowsOf(rich, "Rich", true).readOnly).toBe(1);
    const written = rowsOf(`DATA_BLOCK "W" VAR S { ExternalWritable := 'False' } : Struct A : Int; END_STRUCT; END_VAR BEGIN END_DATA_BLOCK`, "W", true);
    expect(written.rows).toEqual([]);
    expect(written.readOnly).toBe(1);
  });

  // Rule: a type DataRelay cannot pass gives no row and is named once,
  // however many members or elements use it; an array with bounds that are
  // not numbers is named as an array. Tried with LDT, LTime, LTime_Of_Day,
  // S5Time and IEC_TIMER from the sample, and a written array of LTime and
  // array bounded by a constant. Risk: a row the server refuses at saving, or
  // members gone with no word.
  it("names the types it cannot pass", () => {
    expect(rowsOf(rich, "Rich").unknownTypes).toEqual(["LDT", "LTime", "LTime_Of_Day", "S5Time", "IEC_TIMER"]);
    const written = rowsOf('DATA_BLOCK "W" VAR A : Array[0..9] of LTime; B : LTime; C : Array[0.."N"] of Int; END_VAR BEGIN END_DATA_BLOCK', "W");
    expect(written.rows).toEqual([]);
    expect(written.unknownTypes).toEqual(["LTime", "Array"]);
  });

  // Rule: a type of the project the file does not hold gives no row and is
  // named once, members and arrays of it alike, while the rest of the block
  // still gives its rows. Tried with the sample generated without dependent
  // blocks, using Recipe and an array of Line, and an instance whose function
  // block is not in the file. Risk: a whole structure gone with no word on
  // how to generate the file.
  it("names the types the file does not hold", () => {
    const found = rowsOf(richAlone, "Rich");
    expect(found.missingTypes).toEqual(["Line", "Recipe"]);
    expect(rowNamed(found, "Rich.Plain")?.type).toBe("Int");
    const instance = rowsOf(instanceAlone, "Instance");
    expect(instance.rows).toEqual([]);
    expect(instance.missingTypes).toEqual(["Fb"]);
  });

  // Rule: a data block of a system type, which no file defines, gives no row
  // and names that type, while the words of a header that say nothing about
  // members name nothing. Tried with a block of IEC_TIMER and one marked
  // NON_RETAIN. Risk: a block that imports nothing with no word why.
  it("names the system type a block is made of", () => {
    const timer = rowsOf('DATA_BLOCK "T" NON_RETAIN IEC_TIMER BEGIN END_DATA_BLOCK', "T");
    expect(timer.rows).toEqual([]);
    expect(timer.unknownTypes).toEqual(["IEC_TIMER"]);
    expect(rowsOf('DATA_BLOCK "P" NON_RETAIN VAR A : Int; END_VAR BEGIN END_DATA_BLOCK', "P").unknownTypes).toEqual([]);
  });

  // Rule: a walk stops at the limit and says so, also when no member gives a
  // row; rows that just fit do not count as cut. Tried with an array of two
  // billion integers, of as many empty structures, and three members against
  // limits of 2 and 3. Risk: a frozen page for one large array, or a part of
  // a block taken for all of it.
  it("stops at the limit and says so", () => {
    const huge = read('DATA_BLOCK "W" VAR A : Array[0..2000000000] of Int; END_VAR BEGIN END_DATA_BLOCK');
    const cutRows = leaves(huge, ["W"]);
    expect(cutRows.rows).toHaveLength(4096);
    expect(cutRows.cut).toBe(true);
    const empty = read('DATA_BLOCK "W" VAR A : Array[0..2000000000] of Struct END_STRUCT; END_VAR BEGIN END_DATA_BLOCK');
    expect(leaves(empty, ["W"]).cut).toBe(true);
    const three = read('DATA_BLOCK "W" VAR A : Int; B : Int; C : Int; END_VAR BEGIN END_DATA_BLOCK');
    expect(leaves(three, ["W"], { limit: 2 })).toMatchObject({
      cut: true,
      rows: [{ name: "W.A" }, { name: "W.B" }],
    });
    expect(leaves(three, ["W"], { limit: 3 }).cut).toBe(false);
  });

  // Rule: what a file holds without giving a row counts towards the limit
  // too, an array of more dimensions than TIA Portal compiles is no array the
  // page knows, and any number of blocks is gone through in a moment. Tried
  // with members nobody may read in an array of a million structures, with an
  // array of five thousand dimensions, and with fifty thousand empty blocks.
  // Risk: a file made by hand freezing the page or running it out of stack.
  it("ends on a file that gives no rows", () => {
    const unread = Array.from({ length: 50 }, (_, at) => `M${at} { ExternalAccessible := 'False'} : Int;`).join(" ");
    const hidden = leaves(read(`DATA_BLOCK "W" VAR A : Array[0..1000000] of Struct ${unread} END_STRUCT; END_VAR BEGIN END_DATA_BLOCK`), ["W"]);
    expect(hidden.cut).toBe(true);
    expect(hidden.hidden).toBeLessThanOrEqual(16 * maxTags + 1);

    const deep = Array.from({ length: 5000 }, () => "0..0").join(",");
    expect(leaves(read(`DATA_BLOCK "W" VAR A : Array[${deep}] of Struct END_STRUCT; END_VAR BEGIN END_DATA_BLOCK`), ["W"]).unknownTypes).toEqual(["Array"]);

    const names = Array.from({ length: 50_000 }, (_, at) => `B${at}`);
    const many = read(names.map((name) => `DATA_BLOCK "${name}" VAR END_VAR BEGIN END_DATA_BLOCK`).join("\n"));
    const start = performance.now();
    leaves(many, names);
    expect(performance.now() - start).toBeLessThan(2000);
  });

  // Rule: an array whose bounds are past the integers a number holds exactly is
  // no array the page knows. Tried with a dimension of ten million
  // elements over one whose bounds have four hundred digits, which count as
  // infinite and hold no element to stop at. Risk: a file made by hand that
  // freezes the page.
  it("knows no array of bounds it cannot count", () => {
    const nines = "9".repeat(400);
    const found = rowsOf(`DATA_BLOCK "W" VAR A : Array[0..9999999, ${nines}..${nines}] of Struct X : Int; END_STRUCT; END_VAR BEGIN END_DATA_BLOCK`, "W");
    expect(found.unknownTypes).toEqual(["Array"]);
  });

  // Rule: types that hold one another are gone into as deep as a file may nest
  // in its text and no deeper: past it the walk fails with a word of its own,
  // for the page to refuse the file. Tried with as many types as are gone into,
  // and with twenty thousand. Risk: a file made by hand running the page out of
  // stack, or half a block taken for all of it.
  it("fails on types nested past any TIA's", () => {
    const chain = (count: number) => {
      const types = Array.from({ length: count }, (_, at) => `TYPE "T${at}" STRUCT N : ${at + 1 < count ? `"T${at + 1}"` : "Int"}; END_STRUCT; END_TYPE`);
      return `${types.join("\n")}\nDATA_BLOCK "W" VAR A : "T0"; END_VAR BEGIN END_DATA_BLOCK`;
    };
    expect(rowsOf(chain(31), "W").rows).toHaveLength(1);
    expect(() => rowsOf(chain(20_000), "W")).toThrow("nest too deep");
  });

  // Rule: a type that holds itself, directly or through another, ends where
  // it comes back and is named as missing. Tried with A holding B holding A.
  // Risk: a file made by hand running the page out of stack.
  it("ends a type that holds itself", () => {
    const found = rowsOf(
      `TYPE "A" STRUCT B : "B"; X : Int; END_STRUCT; END_TYPE
       TYPE "B" STRUCT A : "A"; END_STRUCT; END_TYPE
       DATA_BLOCK "W" VAR M : "A"; END_VAR BEGIN END_DATA_BLOCK`,
      "W",
    );
    expect(found.rows.map((row) => row.name)).toEqual(["W.M.X"]);
    expect(found.missingTypes).toEqual(["A"]);
  });
});

describe("a file that is not a TIA source", () => {
  // Rule: a file this reader does not understand gives no rows but the line
  // where it stopped, wherever that is: other text, a member broken in the
  // middle, a block or a string never closed, nesting or a name past any
  // TIA's. Tried with one of each. Risk: half a data block taken for all of it,
  // or a name of millions of letters written again for each element of an array
  // until the page freezes.
  it("is refused with the line where reading stopped", () => {
    expect(readSource("hello world")).toEqual({ unreadableAt: 1 });
    expect(readSource('DATA_BLOCK "W"\nVAR\n  A Int;\nEND_VAR\nBEGIN\nEND_DATA_BLOCK')).toEqual({ unreadableAt: 3 });
    expect(readSource('DATA_BLOCK "W"\nVAR\n  A : Int;\nEND_VAR\nBEGIN\n')).toHaveProperty("unreadableAt");
    expect(readSource('DATA_BLOCK "W"\nVAR\n  A : Int;\n')).toHaveProperty("unreadableAt");
    expect(readSource(`DATA_BLOCK "W"\nVAR\n  A : String := 'open;\nEND_VAR\nBEGIN\nEND_DATA_BLOCK`)).toEqual({ unreadableAt: 3 });
    for (const name of ["A".repeat(257), `"${"A".repeat(257)}"`]) {
      expect(readSource(`DATA_BLOCK "W"\nVAR\n  ${name} : Int;\nEND_VAR\nBEGIN\nEND_DATA_BLOCK`)).toEqual({ unreadableAt: 3 });
    }
    const nested = "Array[0..1] of ".repeat(40);
    expect(readSource(`DATA_BLOCK "W" VAR A : ${nested}Int; END_VAR BEGIN END_DATA_BLOCK`)).toEqual({ unreadableAt: 1 });
  });

  // Rule: a file of types alone is read and holds no data block, for the page
  // to say so. Tried with a type. Risk: an empty import with no word why.
  it("holds no data block when it holds only types", () => {
    expect(read('TYPE "A" STRUCT X : Int; END_STRUCT; END_TYPE').parts).toEqual([]);
  });
});

describe("the types a TIA source maps to", () => {
  // Rule: a type maps only to one the catalog lists for the controller, by
  // its name or one of TIA's other spellings; one the catalog lacks counts as
  // a type DataRelay cannot pass, spelled as the file writes it, and a text's
  // length is read whether its type is listed or not. Tried with Int,
  // Time_Of_Day and String[20] against a catalog without them. Risk: a row
  // of a type the server refuses at saving, or a whole file refused for one
  // type.
  it("maps a type only to one the catalog lists", () => {
    const fewer = importer.read('DATA_BLOCK "W" VAR A : Int; B : Time_Of_Day; T : String[20]; C : DInt; END_VAR BEGIN END_DATA_BLOCK', ["DInt"]);
    if ("unreadableAt" in fewer) {
      throw new Error("Unreadable");
    }
    const found = leaves(fewer, ["W"]);
    expect(found.rows.map((row) => row.name)).toEqual(["W.C"]);
    expect(found.unknownTypes).toEqual(["Int", "Time_Of_Day", "String"]);
  });
});

describe("the last member of an address", () => {
  // Rule: the last member of a tag's address is its last name without TIA's
  // quotes, an element's index kept, a dot inside quotes part of the name;
  // nothing for an empty address. Tried with quoted and bare members, an
  // element, a block with a dot in its name and blanks. Risk: a written tag
  // linked to the wrong datum by name.
  it("is the last name, unquoted", () => {
    expect(['"DB"."Lot"', "DB.Lot", '"DB"."Arr"[2]', '"My.DB"."Lot"', "  "].map(page.lastMember)).toEqual(["Lot", "Lot", "Arr[2]", "Lot", null]);
  });
});
