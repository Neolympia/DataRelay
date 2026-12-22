// Mechanical guard over the documents: every path a tracked document cites
// in backticks exists, since a reader who follows a stale one concludes the
// rest is stale too.
//
// Usage: node scripts/doc-guards.mjs
// Prints path:line: problem for each one found and exits 1 if there is any.

import { dirname, posix } from "node:path";
import { isMain, read, trackedFiles } from "./repository.mjs";

const extensions = "md|cs|csproj|props|slnx|resx|json|mjs|js|ts|tsx|sh|ps1|yml|yaml|txt|css|html|editorconfig";

// A path is a run of name characters holding a slash or ending in a file
// extension; a placeholder (<…>), a pattern (*) or a command (a space) is
// not a path.
const pathLike = new RegExp(`^[\\w.\\-/]*(?:/[\\w.\\-]+|\\.(?:${extensions}))/?$`);

/**
 * The paths a document cites in backticks, outside fenced code blocks.
 * @param {string} text
 * @returns {Array<{line: number, path: string}>}
 */
export function citedPaths(text) {
    const found = [];
    let fenced = false;
    text.split(/\r?\n/).forEach((line, index) => {
        if (/^\s*```/.test(line)) {
            fenced = !fenced;
            return;
        }
        if (fenced) {
            return;
        }
        for (const [, cited] of line.matchAll(/`([^`]+)`/g)) {
            if (pathLike.test(cited) && /[a-z]/i.test(cited)) {
                found.push({ line: index + 1, path: cited.replace(/\/$/, "") });
            }
        }
    });
    return found;
}

/**
 * Whether a cited path is one of the repository's at all: its first part
 * names something tracked. A file the program writes while it runs, such as
 * an account store or a certificate folder, a path in another repository or
 * outside this one (../), a web route or a system folder (/…) starts with a
 * name the repository does not have.
 * @param {string} path
 * @param {Set<string>} names the last part of every tracked file and folder
 */
export function isRepositoryPath(path, names) {
    return names.has(path.split("/")[0]);
}

/**
 * Whether a cited path names a tracked file or folder: from the root, from
 * the document's folder, or as the end of a tracked path, which is how a
 * table of the layout names what sits inside a folder it already named.
 * @param {string} path
 * @param {string} document
 * @param {Set<string>} tracked every tracked file and every folder holding one
 */
export function exists(path, document, tracked) {
    const here = posix.normalize(posix.join(dirname(document).replace(/\\/g, "/"), path));
    if (tracked.has(path) || tracked.has(here)) {
        return true;
    }
    for (const candidate of tracked) {
        if (candidate.endsWith(`/${path}`)) {
            return true;
        }
    }
    return false;
}

function main() {
    const files = trackedFiles();
    const tracked = new Set(files);
    for (const file of files) {
        for (let folder = posix.dirname(file); folder !== "."; folder = posix.dirname(folder)) {
            tracked.add(folder);
        }
    }
    const names = new Set([...tracked].map((path) => posix.basename(path)));
    const problems = [];
    for (const document of files.filter((path) => path.endsWith(".md"))) {
        for (const { line, path } of citedPaths(read(document) ?? "")) {
            if (isRepositoryPath(path, names) && !exists(path, document, tracked)) {
                problems.push(`${document}:${line}: cites a path that does not exist: ${path}`);
            }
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
