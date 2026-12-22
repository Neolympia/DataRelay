// Mechanical guard over what a change can leave behind: a variable the
// documents and scripts still name after the code stopped reading it, and a
// text of the page that nothing shows any more. Both keep working, so
// nothing else ever fails on them. A text counts as shown only where a
// source writes its key out whole; the page never composes a key in a
// template (`role.${role}`), since that would hide which keys it reaches, and
// the guard reports each one: a family of keys is a table written out.
//
// Usage: node scripts/leftover-guards.mjs
// Prints path:line: problem for each one found and exits 1 if there is any.

import { isMain, read, trackedFiles } from "./repository.mjs";

const web = "src/DataRelay.WebStudio/web/";
const reference = `${web}src/i18n/en.ts`;

/**
 * The variables a text names, with their lines; the family as a whole
 * (DATARELAY_*) names none.
 * @param {string} text
 * @returns {Array<{line: number, name: string}>}
 */
export function namedVariables(text) {
    const found = [];
    text.split(/\r?\n/).forEach((line, index) => {
        for (const [name] of line.matchAll(/\bDATARELAY_[A-Z0-9_]+/g)) {
            found.push({ line: index + 1, name });
        }
    });
    return found;
}

/**
 * The variables code reads: a name written as a string, or one taken from
 * process.env. Only code is read for them (see main): a document or a
 * test's example that quotes a name does not read it. The family's bare
 * prefix is not a read, or it would cover every variable.
 * @param {string} text
 * @returns {string[]}
 */
export function readVariables(text) {
    return [...text.matchAll(/"(DATARELAY_[A-Z0-9_]+)"|process\.env\.(DATARELAY_[A-Z0-9_]+)/g)].map(([, quoted, env]) => quoted ?? env);
}

/**
 * The keys of the reference language, with their lines: the quoted names at
 * the start of a line of its object.
 * @param {string} text
 * @returns {Array<{line: number, key: string}>}
 */
export function referenceKeys(text) {
    const found = [];
    text.split(/\r?\n/).forEach((line, index) => {
        const key = /^\s*"([\w.-]+)":/.exec(line)?.[1];
        if (key !== undefined) {
            found.push({ line: index + 1, key });
        }
    });
    return found;
}

/**
 * The strings a source holds in any quotes: the keys it writes out, which
 * are the only ones the guard sees as shown.
 * @param {string} text
 * @returns {Set<string>}
 */
export function keyUses(text) {
    return new Set([...text.matchAll(/(["'`])([\w.-]+)\1/g)].map(([, , value]) => value));
}

/**
 * The keys a source composes in a template, such as `role.${role}`, with
 * their lines: a template that starts with a dotted prefix and holds a
 * variable. A composed key hides which keys it reaches, so a key left behind
 * would never be found; the page writes a table of keys instead.
 * @param {string} text
 * @returns {Array<{line: number, template: string}>}
 */
export function composedKeys(text) {
    const found = [];
    for (const match of text.matchAll(/`([\w.-]*(?:\$\{[^}`]*\}[\w.-]*)+)`/g)) {
        if (/^[a-z][\w-]*\./i.test(match[1].split("${")[0])) {
            found.push({ line: text.slice(0, match.index).split("\n").length, template: match[0] });
        }
    }
    return found;
}

/**
 * Whether a file of the page can show a text: its sources, but not the
 * languages themselves, nor the tests, which only check what is shown.
 * The server's own C# counts too, since a refusal or a finding arrives with
 * its key as its code.
 * @param {string} path
 */
export function canShow(path) {
    if (path.startsWith(`${web}src/`)) {
        return /\.tsx?$/.test(path) && !path.startsWith(`${web}src/i18n/`) && !/\.test\.tsx?$/.test(path);
    }
    return path.startsWith("src/") && path.endsWith(".cs");
}

function main() {
    const files = trackedFiles().filter((path) => path !== "scripts/leftover-guards.mjs" && path !== "tests/scripts/leftover-guards.test.mjs");
    const texts = new Map(files.map((path) => [path, read(path) ?? ""]));
    const problems = [];

    const variables = new Set([...texts].filter(([path]) => /\.(?:cs|tsx?|m?js)$/.test(path)).flatMap(([, text]) => readVariables(text)));
    for (const [path, text] of texts) {
        for (const { line, name } of namedVariables(text)) {
            if (!variables.has(name)) {
                problems.push(`${path}:${line}: names a variable no code reads: ${name}`);
            }
        }
    }

    const sources = [...texts].filter(([path]) => canShow(path));
    const uses = new Set(sources.flatMap(([, text]) => [...keyUses(text)]));
    for (const [path, text] of sources.filter(([path]) => path.startsWith(web))) {
        for (const { line, template } of composedKeys(text)) {
            problems.push(`${path}:${line}: composes a translation key in a template: ${template}`);
        }
    }
    for (const { line, key } of referenceKeys(texts.get(reference) ?? "")) {
        if (!uses.has(key)) {
            problems.push(`${reference}:${line}: a text nothing shows: ${key}`);
        }
    }

    for (const problem of problems) {
        console.log(problem);
    }
    process.exitCode = problems.length === 0 ? 0 : 1;
}

if (isMain(import.meta.url)) {
    main();
}
