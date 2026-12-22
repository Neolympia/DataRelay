// Mechanical guard over the generic code and documents: the contracts, the
// engine, the studio, its page and the general documents name no piece. A
// controller, a protocol, a bridge, a database provider or a device probe is
// added as a project of its own; generic text that named one would have to
// change with every piece added, and would quietly assume the first one.
//
// Usage: node scripts/piece-guards.mjs
// Prints path:line: problem for each one found and exits 1 if there is any.

import { posix } from "node:path";
import { isMain, read, trackedFiles } from "./repository.mjs";

/**
 * A name as prose and code write it: as it is, with its first letter in lower
 * case, all in lower case, all in capitals or in capitals with its parts
 * apart (`SQL_SERVER`), alone or as one part of an identifier
 * (`SiemensController`, `IOpcUaDialect`, `sqlServerX`, `S7_1500`), never as
 * the start or the end of a longer word (`tiara`, `RS7`).
 * @param {string} name in Pascal case, as `SqlServer`
 */
export function identifier(name) {
    const snake = name.replace(/([a-z0-9])([A-Z])/g, "$1_$2").toUpperCase();
    const forms = [name, name[0].toLowerCase() + name.slice(1), name.toLowerCase(), name.toUpperCase(), snake];
    // Inside an identifier, after a lower-case letter or a capital (an
    // interface's I); a name of capitals alone (S7) only after a lower-case one.
    const before = /[a-z]/.test(name) ? "[A-Za-z0-9]" : "[a-z0-9]";
    return new RegExp(`(?<![A-Za-z0-9])(?:${forms.join("|")})(?![a-z])|(?<=${before})${name}(?![a-z])`);
}

// The words that give each piece away, by the last part of its project's
// name: its own name and what only it says, as identifiers or as words of a
// sentence. A bridge (OpcUa.Siemens) is given away by the words of its two
// ends.
export const pieceWords = {
    Siemens: [identifier("Siemens"), identifier("S7"), identifier("Tia")],
    OpcUa: [identifier("OpcUa"), /\bOPC[ -]UA\b/i, /\bopc\.tcp\b/i],
    SqlServer: [
        identifier("SqlServer"),
        /\bSQL Server\b/i,
        identifier("SqlClient"),
        identifier("SqlDbType"),
        identifier("Nvarchar"),
        /\bT-SQL\b/i,
        identifier("Openjson"),
        /\bFOR JSON\b/i,
    ],
    Snmp: [identifier("Snmp"), identifier("Lldp"), identifier("SysDescr")],
    Profinet: [identifier("Profinet"), identifier("Dcp"), identifier("Npcap"), identifier("Pcap")],
};

// Where the generic code and documents are. The README, the product's
// description and the installation guides stay out: they describe DataRelay
// as it ships, with the pieces it ships, and change when it ships another.
const scanned = [
    "src/DataRelay.Contracts/",
    "src/DataRelay.Engine/",
    "src/DataRelay.WebStudio/",
    "docs/integrators.md",
    "docs/block-transactions.md",
    "docs/mcp.md",
];

// Text files only: fonts and lists of words are not written by us.
const textFile = /\.(?:cs|csproj|resx|ts|tsx|mts|mjs|js|md|css|html)$/;

// Inside the scanned folders, what names the pieces by design.
const byDesign = [
    // Every text of the page, the pieces' labels and messages among them,
    // has one source, the translations.
    /^src\/DataRelay\.WebStudio\/web\/src\/i18n\//,
    // The page's unit tests fix their own data, as the .NET tests do; the
    // architecture tests keep those apart from the pieces.
    /\.test\.tsx?$/,
];

// Files that name a piece for a reason the rules above do not cover, each
// with that reason. One that no longer names a piece is reported, so the list
// only shrinks.
export const exceptions = {
    "src/DataRelay.WebStudio/web/e2e/installation.mjs":
        "the browser tests' installation parks a PLC certificate in the folder of the protocol that keeps them, and reads the bench's address from that protocol's variable",
};

/**
 * The pieces a line names, with the word that gives each away.
 * @param {string} line
 * @returns {Array<{piece: string, word: string}>}
 */
export function namedPieces(line) {
    const found = [];
    for (const [piece, words] of Object.entries(pieceWords)) {
        const matches = words.map((word) => word.exec(line)).filter((match) => match !== null);
        if (matches.length > 0) {
            const first = matches.reduce((earliest, match) => (match.index < earliest.index ? match : earliest));
            found.push({ piece, word: first[0] });
        }
    }
    return found;
}

/**
 * Whether a tracked file is generic text the guard reads: in a scanned place,
 * a text file, not one that names the pieces by design, and not a browser
 * test named after a piece (`e2e/siemens.spec.ts`), which is that piece's.
 * @param {string} path
 */
export function isScanned(path) {
    if (!scanned.some((place) => path === place || (place.endsWith("/") && path.startsWith(place)))) {
        return false;
    }
    if (!textFile.test(path) || byDesign.some((pattern) => pattern.test(path))) {
        return false;
    }
    const name = posix.basename(path).toLowerCase();
    const pieces = Object.keys(pieceWords).map((piece) => piece.toLowerCase());
    return !(path.includes("/e2e/") && pieces.some((piece) => name.startsWith(piece)));
}

/**
 * The problems of the files given, as path:line: text.
 * @param {Map<string, string>} files path → content, the scanned ones only
 * @param {Record<string, string>} excepted
 */
export function problemsOf(files, excepted) {
    const problems = [];
    for (const [path, text] of files) {
        const lines = text.split(/\r?\n/);
        const named = lines.flatMap((line, index) => namedPieces(line).map((each) => ({ line: index + 1, ...each })));
        if (Object.hasOwn(excepted, path)) {
            if (named.length === 0) {
                problems.push(`${path}:1: is an exception of scripts/piece-guards.mjs but names no piece: remove it from the list`);
            }
            continue;
        }
        for (const { line, piece, word } of named) {
            problems.push(`${path}:${line}: names the piece ${piece} ("${word}") in generic code or text`);
        }
    }
    for (const path of Object.keys(excepted)) {
        if (!files.has(path)) {
            problems.push(`${path}:1: is an exception of scripts/piece-guards.mjs but is not a scanned file: remove it from the list`);
        }
    }
    return problems;
}

/**
 * The pieces' projects that have no words in pieceWords: a new piece is
 * given words before it is merged, or the guard would not see it.
 * @param {string[]} paths tracked files
 */
export function piecesWithoutWords(paths) {
    const projects = new Set();
    for (const path of paths) {
        const project = /^src\/DataRelay\.(?:Controllers|Protocols|Databases|Probes)\.([\w.]+)\//.exec(path);
        if (project) {
            projects.add(project[1]);
        }
    }
    return [...projects].filter((project) => !project.split(".").every((part) => Object.hasOwn(pieceWords, part)));
}

function main() {
    const tracked = trackedFiles();
    const files = new Map(tracked.filter(isScanned).map((path) => [path, read(path) ?? ""]));
    const problems = problemsOf(files, exceptions);
    for (const project of piecesWithoutWords(tracked)) {
        problems.push(`scripts/piece-guards.mjs:1: the piece ${project} has no words in pieceWords`);
    }
    for (const problem of problems) {
        console.log(problem);
    }
    process.exitCode = problems.length === 0 ? 0 : 1;
}

if (isMain(import.meta.url)) {
    main();
}
