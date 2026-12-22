// What every guard reads the repository through: the files git tracks, each
// read as text, and whether a guard is the script node was asked to run (its
// functions are also imported by its tests).

import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

export const root = fileURLToPath(new URL("..", import.meta.url));

/**
 * The files git tracks, by their path from the root with "/" between folders;
 * with untracked, also those not yet added that git does not ignore.
 * @param {{untracked?: boolean}} [options]
 * @returns {string[]}
 */
export function trackedFiles({ untracked = false } = {}) {
    const args = untracked ? ["ls-files", "--cached", "--others", "--exclude-standard", "-z"] : ["ls-files", "-z"];
    return execFileSync("git", args, { cwd: root, encoding: "utf8" })
        .split("\0")
        .filter((path) => path !== "");
}

/**
 * A file's text, or null for a file tracked but deleted in the working copy.
 * @param {string} path
 * @returns {string | null}
 */
export function read(path) {
    try {
        return readFileSync(join(root, path), "utf8");
    } catch {
        return null;
    }
}

/**
 * Whether the module whose import.meta.url this is was run by node, rather
 * than imported.
 * @param {string} url
 */
export function isMain(url) {
    return process.argv[1] !== undefined && fileURLToPath(url) === process.argv[1];
}
