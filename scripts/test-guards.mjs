// Mechanical guard over the tests: every test carries, right above it, a
// comment with the rule it protects and the risk it avoids, which nothing
// else would ask for; no test is switched off; and no comment sends the
// reader to another test for its reason, since tests move and the reason
// must travel with each. Whether a comment states the whole rule is left to
// review: only its presence can be checked by a machine.
//
// Usage: node scripts/test-guards.mjs
// Prints path:line: problem for each one found and exits 1 if there is any.

import { isMain, read, trackedFiles } from "./repository.mjs";

// These files spell out what they look for.
const exempt = new Set(["scripts/test-guards.mjs", "tests/scripts/test-guards.test.mjs"]);

// A test is skipped by an attribute or a call, or the others are by `only`.
// Skipping where the check cannot apply (Assert.SkipWhen, test.skipIf) is not
// switching it off: the reason is in the code, and it runs everywhere else.
const switchedOff = /Skip\s*=|Assert\.Skip\(|\b(?:it|describe|test)\.(?:skip|only|todo|fixme)\b|\bx(?:it|describe|test)\(/g;

const elsewhere = /\b(?:(?:the )?(?:test|one|case)s? (?:above|below)|(?:as|see) (?:above|below)|same (?:rule )?as (?:above|before)|previous (?:test|one))\b/gi;

/**
 * Whether a file holds tests, and how they are declared.
 * @param {string} path
 * @returns {RegExp | null} matching the line that opens a test
 */
function testLine(path) {
    if (/^tests\/.*\.cs$/.test(path)) {
        return /^\s*\[(?:Fact|Theory)\b/;
    }
    // The page's and the scripts' tests, and the browser's (.spec.ts).
    if (/\.(?:test|spec)\.(?:ts|tsx|mjs)$/.test(path)) {
        // it("…"), test("…"), it.each(…)("…") and test.prop(…)("…"); not
        // what sets the tests up, such as test.use(…) or test.beforeEach(…),
        // nor what a test says of itself inside, such as test.setTimeout(…).
        return /^\s*(?:it|test)\s*(?:\(|\.(?!(?:use|describe|(?:before|after)(?:Each|All)|setTimeout|slow)\b))/;
    }
    return null;
}

/** @param {string} line */
function isComment(line) {
    const trimmed = line.trim();
    return /^(?:\/\/|\/\*|\*)/.test(trimmed) || trimmed.endsWith("*/");
}

/**
 * The tests of a file, each with the comment right above it, or null when
 * there is none. Attributes between the comment and the test are allowed.
 * @param {string} text
 * @param {string} path
 * @returns {Array<{line: number, comment: string | null}>}
 */
export function testsOf(text, path) {
    const opens = testLine(path);
    if (opens === null) {
        return [];
    }
    const lines = text.split(/\r?\n/);
    const found = [];
    for (let i = 0; i < lines.length; i++) {
        if (!opens.test(lines[i])) {
            continue;
        }
        let above = i - 1;
        while (above >= 0 && /^\s*\[/.test(lines[above]) && !isComment(lines[above])) {
            above--;
        }
        const comment = [];
        while (above >= 0 && isComment(lines[above])) {
            comment.unshift(lines[above].trim());
            above--;
        }
        found.push({ line: i + 1, comment: comment.length === 0 ? null : comment.join("\n") });
    }
    return found;
}

/**
 * The problems of a test file.
 * @param {string} text
 * @param {string} path
 * @returns {Array<{line: number, problem: string}>}
 */
export function problems(text, path) {
    if (testLine(path) === null) {
        return [];
    }
    const found = [];
    for (const { line, comment } of testsOf(text, path)) {
        if (comment === null) {
            found.push({ line, problem: "no comment with its rule above the test" });
        } else {
            for (const m of comment.matchAll(elsewhere)) {
                found.push({ line, problem: `its comment points at another test: ${m[0]}` });
            }
        }
    }
    for (const m of text.matchAll(switchedOff)) {
        found.push({ line: text.slice(0, m.index).split("\n").length, problem: `switched off: ${m[0]}` });
    }
    return found.sort((a, b) => a.line - b.line);
}

function main() {
    const files = trackedFiles().filter((path) => testLine(path) !== null && !exempt.has(path));
    let any = false;
    for (const path of files) {
        const text = read(path);
        if (text === null) {
            continue;
        }
        for (const { line, problem } of problems(text, path)) {
            console.log(`${path}:${line}: ${problem}`);
            any = true;
        }
    }
    process.exitCode = any ? 1 : 0;
}

if (isMain(import.meta.url)) {
    main();
}
