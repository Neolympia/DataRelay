// @ts-check
// What a Siemens PLC needs in the page: the last member of an address, and
// the tags of the source TIA Portal writes with "Generate source from blocks",
// the file a data block is imported from when its PLC cannot be browsed. The
// rules of that file were read from what TIA Portal V20 itself generates
// (samples/). Plain JavaScript, typed by its comments, so the controller's
// assembly carries it as written and building it needs no Node.

/** @import { ControllerPage, ImportedRow, ImportedRows, ImportOptions, ImportFile, Unreadable } from "../../DataRelay.Engine/Pieces/ControllerPage" */

/**
 * @typedef {{ kind: "value"; type: string; maxLength: number | null }
 *   | { kind: "struct"; members: TiaMember[] }
 *   | { kind: "array"; bounds: [number, number][] | null; of: TiaType }
 *   | { kind: "named"; name: string }
 *   | { kind: "other"; name: string }} TiaType
 * An array has no bounds when they are not numbers, such as a constant of the
 * project. A named type is the project's, which the file may hold; another
 * is one of the system DataRelay cannot pass, such as LTime or IEC_TIMER.
 */

/** @typedef {{ name: string; type: TiaType; accessible: boolean; writable: boolean }} TiaMember */

/** @typedef {{ dataBlocks: { name: string; body: TiaType }[]; types: Map<string, TiaMember[]> }} TiaSource */

/** @typedef {{ kind: "word" | "quoted" | "number" | "text" | "symbol" | "end"; text: string }} Token */

class UnreadableLine extends Error {
  /** @param {number} line */
  constructor(line) {
    super(`Line ${line}`);
    this.line = line;
  }
}

const wordAt = /[\p{L}_][\p{L}\p{N}_]*/uy;
const numberAt = /\d+/y;

// Reads tokens on demand rather than all at once: a block's title and its
// code may hold an apostrophe that opens no string, and those are skipped by
// line, unread.
/** @param {string} text */
function scanner(text) {
  let at = 0;
  /** @returns {never} */
  const fail = () => {
    throw new UnreadableLine(text.slice(0, at).split("\n").length);
  };

  const skipLine = () => {
    const end = text.indexOf("\n", at);
    at = end < 0 ? text.length : end;
  };

  const skipBlanks = () => {
    for (;;) {
      // A file read as a text has lost its byte order mark; a string may not.
      while (at < text.length && (/\s/.test(text[at]) || text[at] === "﻿")) {
        at++;
      }
      const opening = text.slice(at, at + 2);
      if (opening === "//") {
        skipLine();
      } else if (opening === "(*" || opening === "/*") {
        const close = text.indexOf(opening === "(*" ? "*)" : "*/", at + 2);
        at = close < 0 ? text.length : close + 2;
      } else {
        return;
      }
    }
  };

  /**
   * @param {RegExp} pattern
   * @returns {string | null}
   */
  const matched = (pattern) => {
    pattern.lastIndex = at;
    const found = pattern.exec(text)?.[0] ?? null;
    if (found !== null) {
      at += found.length;
    }
    return found;
  };

  /** @returns {Token} */
  const next = () => {
    skipBlanks();
    if (at >= text.length) {
      return { kind: "end", text: "" };
    }
    const word = matched(wordAt);
    if (word !== null) {
      return word.length > longestName ? fail() : { kind: "word", text: word };
    }
    const number = matched(numberAt);
    if (number !== null) {
      return { kind: "number", text: number };
    }
    if (text[at] === '"') {
      const close = text.indexOf('"', at + 1);
      const lineEnd = text.indexOf("\n", at);
      if (close < 0 || (lineEnd >= 0 && lineEnd < close) || close - at > longestName) {
        return fail();
      }
      const name = text.slice(at + 1, close);
      at = close + 1;
      return { kind: "quoted", text: name };
    }
    if (text[at] === "'") {
      // Inside a string the escape is the dollar: 'it$'s'.
      const start = ++at;
      while (at < text.length && text[at] !== "'" && text[at] !== "\n") {
        at += text[at] === "$" ? 2 : 1;
      }
      if (text[at] !== "'") {
        return fail();
      }
      return { kind: "text", text: text.slice(start, at++) };
    }
    const pair = text.slice(at, at + 2);
    const symbol = pair === ":=" || pair === ".." ? pair : text[at];
    at += symbol.length;
    return { kind: "symbol", text: symbol };
  };

  /** @returns {Token} */
  const peek = () => {
    const from = at;
    const token = next();
    at = from;
    return token;
  };

  // Past the line that ends a block. What comes before it is the block's
  // values or its code, which may hold anything. Searched where it stands: a
  // copy of the rest of the file for each block would be the square of it.
  /** @param {string} ending */
  const skipTo = (ending) => {
    const here = new RegExp(`[ \\t]*${ending}\\b`, "iy");
    const later = new RegExp(`^[ \\t]*${ending}\\b`, "gim");
    here.lastIndex = at;
    later.lastIndex = at;
    const found = here.exec(text) ?? later.exec(text);
    if (!found) {
      at = text.length;
      return fail();
    }
    at = found.index + found[0].length;
  };

  return { next, peek, skipLine, skipTo, fail };
}

/** @typedef {ReturnType<typeof scanner>} Scanner */

/**
 * @param {Token} token
 * @param {string} word
 */
const isWord = (token, word) => token.kind === "word" && token.text.toUpperCase() === word;

/**
 * @param {Token} token
 * @param {string} symbol
 */
const isSymbol = (token, symbol) => token.kind === "symbol" && token.text === symbol;

/**
 * @param {Scanner} scan
 * @param {string} symbol
 */
function expectSymbol(scan, symbol) {
  if (!isSymbol(scan.next(), symbol)) {
    scan.fail();
  }
}

// The other ways TIA spells a type, beside the one the catalog names in
// another case, as TIA writes Int for INT.
const spellings = new Map([
  ["TOD", "TimeOfDay"],
  ["TIME_OF_DAY", "TimeOfDay"],
  ["DT", "DateAndTime"],
  ["DATE_AND_TIME", "DateAndTime"],
]);

// What TIA gives a STRING or WSTRING declared without a length.
const defaultTextLength = 254;

// Far beyond what TIA nests: it keeps a file made by hand from running the
// reader out of stack.
const deepestNesting = 32;

// Well past the names TIA Portal takes: each is written again in the address
// of every row below it.
const longestName = 256;

// The text between brackets, the opening one already read.
/**
 * @param {Scanner} scan
 * @returns {string}
 */
function bracketed(scan) {
  let inside = "";
  for (;;) {
    const token = scan.next();
    if (token.kind === "end") {
      return scan.fail();
    }
    if (isSymbol(token, "]")) {
      return inside;
    }
    inside += token.kind === "quoted" ? `"${token.text}"` : token.text;
  }
}

/**
 * @param {string} text
 * @returns {[number, number][] | null}
 */
function boundsOf(text) {
  if (text.split(",", mostDimensions + 1).length > mostDimensions) {
    return null;
  }
  if (!/^-?\d+\.\.-?\d+(,-?\d+\.\.-?\d+)*$/.test(text)) {
    return null;
  }
  const bounds = text.split(",").map((pair) => {
    const [low, high] = pair.split("..").map(Number);
    return /** @type {[number, number]} */ ([low, high]);
  });
  // Past the integers a number holds exactly, an array has no count to stop at.
  return bounds.every(([low, high]) => Number.isSafeInteger(low) && Number.isSafeInteger(high) && low <= high) ? bounds : null;
}

/**
 * The reader of one file, over the types the catalog lists for the
 * controller, each found by the name TIA writes in capitals.
 * @param {Scanner} scan
 * @param {Map<string, string>} known
 */
function reader(scan, known) {
  /**
   * @param {number} depth
   * @returns {TiaType}
   */
  const typeOf = (depth) => {
    if (depth > deepestNesting) {
      return scan.fail();
    }
    const token = scan.next();
    if (token.kind === "quoted") {
      return { kind: "named", name: token.text };
    }
    if (token.kind !== "word") {
      return scan.fail();
    }
    const word = token.text.toUpperCase();
    if (word === "STRUCT") {
      return { kind: "struct", members: membersUntil("END_STRUCT", depth + 1) };
    }
    if (word === "ARRAY") {
      expectSymbol(scan, "[");
      const bounds = boundsOf(bracketed(scan));
      if (!isWord(scan.next(), "OF")) {
        return scan.fail();
      }
      return { kind: "array", bounds, of: typeOf(depth + 1) };
    }
    const type = known.get(word);
    if (word !== "STRING" && word !== "WSTRING") {
      return type === undefined ? { kind: "other", name: token.text } : { kind: "value", type, maxLength: null };
    }
    // The length is read even for a text the catalog lacks, which the file
    // still declares.
    /** @type {number | null} */
    let maxLength = defaultTextLength;
    if (isSymbol(scan.peek(), "[")) {
      scan.next();
      const inside = bracketed(scan);
      maxLength = /^\d+$/.test(inside) ? Number(inside) : null;
    }
    return type === undefined ? { kind: "other", name: token.text } : { kind: "value", type, maxLength };
  };

  // { Name := 'value'; ... }, the opening brace already read: the names in
  // capitals, each with its value.
  /** @returns {Map<string, string>} */
  const attributes = () => {
    /** @type {Map<string, string>} */
    const found = new Map();
    let name = "";
    for (;;) {
      const token = scan.next();
      if (token.kind === "end") {
        return scan.fail();
      }
      if (isSymbol(token, "}")) {
        return found;
      }
      if (token.kind === "word") {
        name = token.text.toUpperCase();
      } else if (token.kind === "text") {
        found.set(name, token.text.toUpperCase());
      }
    }
  };

  /**
   * @param {Token} first
   * @param {number} depth
   * @param {boolean} reachable
   * @returns {TiaMember}
   */
  const member = (first, depth, reachable) => {
    if (first.kind !== "word" && first.kind !== "quoted") {
      return scan.fail();
    }
    /** @type {Map<string, string>} */
    let settings = new Map();
    if (isSymbol(scan.peek(), "{")) {
      scan.next();
      settings = attributes();
    }
    expectSymbol(scan, ":");
    const type = typeOf(depth);
    let after = scan.next();
    if (isSymbol(after, ":=")) {
      while (!isSymbol(after, ";") && after.kind !== "end") {
        after = scan.next();
      }
    }
    if (!isSymbol(after, ";")) {
      return scan.fail();
    }
    return {
      name: first.text,
      type,
      // ExternalVisible is not read: TIA says it only hides a member from its
      // own lists. Not yet confirmed on a controller, like the other two marks.
      accessible: reachable && settings.get("EXTERNALACCESSIBLE") !== "FALSE",
      writable: settings.get("EXTERNALWRITABLE") !== "FALSE",
    };
  };

  /**
   * @param {string} closing
   * @param {number} depth
   * @param {boolean} [reachable]
   * @returns {TiaMember[]}
   */
  const membersUntil = (closing, depth, reachable = true) => {
    /** @type {TiaMember[]} */
    const members = [];
    for (;;) {
      const token = scan.next();
      if (isWord(token, closing)) {
        return members;
      }
      members.push(member(token, depth, reachable));
    }
  };

  // A section of an interface whose word was just read. The members of a
  // VAR_IN_OUT are kept but not reachable: an instance holds a pointer there,
  // not the data (not yet confirmed on a controller). Those of a VAR_TEMP or a
  // VAR CONSTANT live in no data block.
  /**
   * @param {string} word
   * @returns {TiaMember[]}
   */
  const section = (word) => {
    let held = word !== "VAR_TEMP";
    while (["RETAIN", "NON_RETAIN", "DB_SPECIFIC", "CONSTANT"].some((each) => isWord(scan.peek(), each))) {
      held &&= !isWord(scan.next(), "CONSTANT");
    }
    const members = membersUntil("END_VAR", 0, word !== "VAR_IN_OUT");
    return held ? members : [];
  };

  // A block's words up to its end: what it holds, and the definition it is an
  // instance of, if any. That definition is quoted when it is the project's and
  // bare when it is the system's, such as IEC_TIMER, which no file holds.
  /**
   * @param {string} ending
   * @returns {{ members: TiaMember[]; of: TiaType | null }}
   */
  const block = (ending) => {
    /** @type {TiaMember[]} */
    const members = [];
    /** @type {TiaType | null} */
    let of = null;
    for (;;) {
      const token = scan.next();
      if (token.kind === "end") {
        return scan.fail();
      }
      const word = token.kind === "word" ? token.text.toUpperCase() : "";
      if (word === ending) {
        return { members, of };
      }
      if (word === "BEGIN") {
        scan.skipTo(ending);
        return { members, of };
      }
      if (word === "TITLE" || word === "AUTHOR" || word === "FAMILY" || word === "NAME" || word === "VERSION") {
        scan.skipLine();
      } else if (word === "STRUCT") {
        members.push(...membersUntil("END_STRUCT", 0));
      } else if (sections.has(word)) {
        members.push(...section(word));
      } else if (isSymbol(token, "{")) {
        attributes();
      } else if (token.kind === "quoted") {
        of = { kind: "named", name: token.text };
      } else if (token.kind === "word") {
        if (!headerWords.has(word)) {
          of = { kind: "other", name: token.text };
        }
      } else if (!isSymbol(token, ";")) {
        return scan.fail();
      }
    }
  };

  /** @returns {string} */
  const blockName = () => {
    const token = scan.next();
    return token.kind === "quoted" || token.kind === "word" ? token.text : scan.fail();
  };

  /** @returns {TiaSource} */
  const source = () => {
    /** @type {TiaSource} */
    const read = { dataBlocks: [], types: new Map() };
    for (;;) {
      const token = scan.next();
      if (token.kind === "end") {
        return read;
      }
      const word = token.kind === "word" ? token.text.toUpperCase() : "";
      if (word === "DATA_BLOCK") {
        const name = blockName();
        const { members, of } = block("END_DATA_BLOCK");
        read.dataBlocks.push({ name, body: of ?? { kind: "struct", members } });
      } else if (word === "TYPE") {
        const name = blockName();
        read.types.set(name, block("END_TYPE").members);
      } else if (word === "FUNCTION_BLOCK") {
        const name = blockName();
        read.types.set(name, block("END_FUNCTION_BLOCK").members);
      } else if (blocksWithoutData.has(word)) {
        scan.skipTo(blocksWithoutData.get(word) ?? "");
      } else {
        return scan.fail();
      }
    }
  };

  return { source };
}

const sections = new Set(["VAR", "VAR_INPUT", "VAR_OUTPUT", "VAR_IN_OUT", "VAR_TEMP"]);

// The words of a block's header that say nothing about its members.
const headerWords = new Set(["NON_RETAIN", "RETAIN", "READ_ONLY", "UNLINKED", "KNOW_HOW_PROTECT"]);

const blocksWithoutData = new Map([
  ["FUNCTION", "END_FUNCTION"],
  ["ORGANIZATION_BLOCK", "END_ORGANIZATION_BLOCK"],
]);

// How many members a walk looks at for each row it may give. An array of a
// billion elements with nothing to pass ends here, not in a frozen page.
const membersPerRow = 16;

// TIA Portal's own limit: an array of more is no array it would compile.
const mostDimensions = 6;

// A name as a station writes it: bare when it is an identifier of TIA
// Portal's SCL, in quotes otherwise ("With Space"). The engine reads
// addresses by the same rule (SiemensAddress).
/**
 * @param {string} name
 * @returns {string}
 */
const written = (name) => (/^[\p{L}_][\p{L}\p{Nd}_]*$/u.test(name) ? name : `"${name}"`);

// Every row the named data blocks give, addressed as a station writes them:
// Types.Lines[2].Speed. An array of one dimension of a type DataRelay
// knows, which one tag holds, is one row, as when browsing; any other array
// gives one row per element, counted from 0 whatever bounds it declares: on
// an S7-1500 Ints[0] is the first element of an Array[1..3] and Ints[3]
// does not exist. An array is one row only up to the most elements the
// station's protocol carries; with none known, never.
/**
 * @param {TiaSource} source
 * @param {readonly string[]} blocks
 * @param {ImportOptions} options
 * @returns {ImportedRows}
 */
function rowsOf(source, blocks, options) {
  /** @type {Set<string>} */
  const unknownTypes = new Set();
  /** @type {Set<string>} */
  const missingTypes = new Set();
  /** @type {ImportedRow[]} */
  const rows = [];
  let hidden = 0;
  let readOnly = 0;
  let cut = false;
  let looked = 0;
  let depth = 0;

  /**
   * @param {string} name
   * @param {string} address
   * @param {string} type
   * @param {number | null} maxLength
   * @param {boolean} writable
   * @param {number | null} [elements]
   */
  const addRow = (name, address, type, maxLength, writable, elements = null) => {
    if (options.writing && !writable) {
      readOnly++;
    } else if (rows.length >= options.limit) {
      cut = true;
    } else {
      rows.push(elements === null ? { name, address, type, maxLength } : { name, address, type, maxLength, elements });
    }
  };

  // Every member looked at counts, those that give no row included: a file
  // may hold any number of them.
  const look = () => {
    if (++looked > options.limit * membersPerRow) {
      cut = true;
    }
  };

  /**
   * @param {TiaMember[]} members
   * @param {string} name
   * @param {string} address
   * @param {boolean} writable
   * @param {string[]} within
   */
  const visitMembers = (members, name, address, writable, within) => {
    // Types that hold one another nest as deep as the file has types.
    if (++depth > deepestNesting) {
      throw new RangeError("Its types nest too deep.");
    }
    for (const each of members) {
      if (cut) {
        break;
      }
      if (each.accessible) {
        visit(each.type, `${name}.${each.name}`, `${address}.${written(each.name)}`, writable && each.writable, within);
      } else {
        hidden++;
        look();
      }
    }
    depth--;
  };

  /**
   * @param {Extract<TiaType, { kind: "array" }>} type
   * @param {string} name
   * @param {string} address
   * @param {boolean} writable
   * @param {string[]} within
   */
  const visitArray = (type, name, address, writable, within) => {
    const element = type.of;
    const bounds = type.bounds;
    if (bounds === null) {
      unknownTypes.add("Array");
    } else if (element.kind === "other") {
      unknownTypes.add(element.name);
    } else if (element.kind === "named" && !source.types.has(element.name)) {
      missingTypes.add(element.name);
    } else if (element.kind === "value" && bounds.length === 1 && bounds[0][1] - bounds[0][0] < (options.mostElements ?? 0)) {
      const [low, high] = bounds[0];
      addRow(name, address, element.type, element.maxLength, writable, high - low + 1);
    } else {
      /** @param {number[]} index */
      const walk = (index) => {
        if (index.length === bounds.length) {
          visit(element, `${name}[${index.join(",")}]`, `${address}[${index.join(",")}]`, writable, within);
          return;
        }
        const [low, high] = bounds[index.length];
        for (let at = 0; at <= high - low && !cut; at++) {
          walk([...index, at]);
        }
      };
      walk([]);
    }
  };

  /**
   * @param {TiaType} type
   * @param {string} name
   * @param {string} address
   * @param {boolean} writable
   * @param {string[]} within
   */
  const visit = (type, name, address, writable, within) => {
    look();
    if (cut) {
      return;
    }
    switch (type.kind) {
      case "value":
        addRow(name, address, type.type, type.maxLength, writable);
        break;
      case "other":
        unknownTypes.add(type.name);
        break;
      case "struct":
        visitMembers(type.members, name, address, writable, within);
        break;
      case "array":
        visitArray(type, name, address, writable, within);
        break;
      case "named": {
        const members = source.types.get(type.name);
        // A type holding itself is no type TIA would compile: it ends here.
        if (members === undefined || within.includes(type.name)) {
          missingTypes.add(type.name);
        } else {
          visitMembers(members, name, address, writable, [...within, type.name]);
        }
        break;
      }
    }
  };

  const named = new Set(blocks);
  for (const { name, body } of source.dataBlocks) {
    if (named.has(name) && !cut) {
      visit(body, name, written(name), true, []);
    }
  }
  return {
    rows,
    hidden,
    readOnly,
    unknownTypes: [...unknownTypes],
    missingTypes: [...missingTypes],
    cut,
  };
}

/**
 * @param {string} text
 * @param {readonly string[]} types
 * @returns {ImportFile | Unreadable}
 */
function read(text, types) {
  const known = new Map(types.map((type) => [type.toUpperCase(), type]));
  for (const [spelling, type] of spellings) {
    if (types.includes(type)) {
      known.set(spelling, type);
    }
  }
  try {
    const source = reader(scanner(text), known).source();
    return {
      parts: source.dataBlocks.map((each) => each.name),
      rows: (blocks, options) => rowsOf(source, blocks, options),
    };
  } catch (error) {
    if (error instanceof UnreadableLine) {
      return { unreadableAt: error.line };
    }
    throw error;
  }
}

// The last member of an address without TIA's quotes: "DB"."Lot" is Lot,
// DB.Lot too, "DB"."Arr"[2] is Arr[2], "My.DB"."Lot" is Lot.
/**
 * @param {string} address
 * @returns {string | null}
 */
function lastMember(address) {
  const last = address
    .trim()
    .match(/(?:"[^"]*"|[^."])+/g)
    ?.at(-1);
  return last === undefined ? null : last.replaceAll('"', "");
}

/** @type {ControllerPage} */
export default {
  lastMember,
  import: { accept: ".db,.scl,.udt", read },
};
