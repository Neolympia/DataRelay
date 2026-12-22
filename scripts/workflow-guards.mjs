// Mechanical guard over the workflows: no GitHub expression stands inside a
// script. GitHub pastes the expression's value into the script's text before
// the shell reads it, so a branch, a tag or a title somebody else chose would
// run as a command, with the workflow's token. A value reaches a script
// through `env:`, where it stays a value. Every expression is refused, not only
// those a stranger can write: which ones those are changes with the event.
//
// Usage: node scripts/workflow-guards.mjs
// Prints path:line: problem for each one found and exits 1 if there is any.

import { isMain, read, trackedFiles } from "./repository.mjs";

// The workflows, and an action of our own wherever its folder is.
const checked = /^\.github\/workflows\/[^/]+\.ya?ml$|(?:^|\/)action\.ya?ml$/;

// What is run as code: a step's `run`, and the `script` handed to
// actions/github-script. The key opens its line, after the dash of a step.
const scriptKey = /^(\s*(?:-\s+)*)(["']?)(?:run|script)\2\s*:(?=\s|$)/;

// The same keys in a step written on one line, between braces.
const inlineKey = /[{,]\s*(["']?)(?:run|script)\1\s*:.*\$\{\{/;

/**
 * Whether the guard reads a tracked file.
 * @param {string} path
 */
export function isChecked(path) {
    return checked.test(path);
}

/**
 * The lines of a workflow where an expression stands inside a script.
 * @param {string} text
 * @returns {number[]}
 */
export function expressionsInScripts(text) {
    const found = [];
    // The column of the key whose script is being read: the script goes on
    // as long as its lines stand further in, blank ones included.
    let column = null;
    text.split(/\r?\n/).forEach((line, index) => {
        if (column !== null && line.trim() !== "" && line.search(/\S/) <= column) {
            column = null;
        }
        if (column === null) {
            column = scriptKey.exec(line)?.[1].length ?? null;
        }
        if (column === null ? inlineKey.test(line) : line.includes("${{")) {
            found.push(index + 1);
        }
    });
    return found;
}

function main() {
    let failed = false;
    for (const path of trackedFiles().filter(isChecked)) {
        for (const line of expressionsInScripts(read(path) ?? "")) {
            console.log(`${path}:${line}: an expression inside a script: pass its value through env and read the variable, in quotes`);
            failed = true;
        }
    }
    process.exitCode = failed ? 1 : 0;
}

if (isMain(import.meta.url)) {
    main();
}
