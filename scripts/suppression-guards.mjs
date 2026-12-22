// Mechanical guard over the analyzers: every warning switched off in the code
// names one rule and gives its reason there, so that whoever meets it can
// tell whether it still holds. Whether the reason is a good one is left to
// review: only its presence can be checked by a machine.
//
// Usage: node scripts/suppression-guards.mjs
// Prints path:line: problem for each one found and exits 1 if there is any.

import { isMain, read, trackedFiles } from "./repository.mjs";

// These files spell out what they look for.
const exempt = new Set(["scripts/suppression-guards.mjs", "tests/scripts/suppression-guards.test.mjs"]);

const checked = /\.(?:cs|ts|tsx|js|mjs)$/;

/**
 * The suppressions of a file that name no single rule or give no reason.
 * @param {string} text
 * @returns {Array<{line: number, problem: string}>}
 */
export function suppressionsWithoutReason(text) {
    const problems = [];
    const add = (/** @type {number} */ index, /** @type {string} */ problem) => problems.push({ line: text.slice(0, index).split("\n").length, problem });
    for (const match of text.matchAll(/#pragma warning disable\b[ \t]*([^\n]*)/g)) {
        if (!/^[A-Z]+\d+[ \t]*\/\/[ \t]*\S/.test(match[1])) {
            add(match.index, "a pragma names one rule, then its reason after //");
        }
    }
    // The attribute up to its closing bracket, which a string may also hold.
    for (const match of text.matchAll(/\[(?:assembly: *|module: *)?(?:\w+\.)*SuppressMessage\(((?:"(?:[^"\\]|\\.)*"|[^"\]])*)\]/g)) {
        if (!/Justification\s*=\s*"\s*[^"\s]/.test(match[1])) {
            add(match.index, "a SuppressMessage carries its Justification");
        }
    }
    for (const match of text.matchAll(/eslint-disable[\w-]*([^\n]*)/g)) {
        if (!/^[ \t]+[@\w/-]+[ \t]+--[ \t]+\w/.test(match[1])) {
            add(match.index, "an eslint-disable names one rule, then its reason after --");
        }
    }
    for (const match of text.matchAll(/@ts-(?:ignore|nocheck)\b|@ts-expect-error(?![ \t]+\w)/g)) {
        add(match.index, "a type error is expected with @ts-expect-error and its reason, never ignored");
    }
    return problems.sort((a, b) => a.line - b.line);
}

if (isMain(import.meta.url)) {
    const files = trackedFiles({ untracked: true });
    let found = 0;
    for (const path of files.filter((each) => checked.test(each) && !exempt.has(each))) {
        const text = read(path);
        if (text === null) {
            continue;
        }
        for (const { line, problem } of suppressionsWithoutReason(text)) {
            console.log(`${path}:${line}: ${problem}`);
            found++;
        }
    }
    process.exitCode = found === 0 ? 0 : 1;
}
