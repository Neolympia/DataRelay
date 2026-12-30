// Mechanical guard over the container image's version. The build writes it
// everywhere else, but compose.yaml, the Dockerfile's label and the guides'
// commands name it by hand: one left behind would have a plant run the version
// before, or an image say it is another.
//
// Usage: node scripts/version-guards.mjs
// Prints path:line: problem for each one found and exits 1 if there is any.

import { isMain, read, trackedFiles } from "./repository.mjs";

// The changelog tells of the versions before too.
const checked = /^(?:compose\.yaml|Dockerfile|(?!CHANGELOG\.md$).+\.md)$/;

// The image with its tag, and the label that says the version. A tag left out
// is Docker's "latest", which is never published.
const named = /\bghcr\.io\/neolympia\/datarelay\b(?::([\w.-]*\w))?|\borg\.opencontainers\.image\.version="?([^"\s\\]*)/gi;

// Where the version has to be, so that a file written anew without it does
// not pass for having nothing wrong.
const required = ["compose.yaml", "Dockerfile"];

/**
 * Whether the guard reads a tracked file.
 * @param {string} path
 */
export function isChecked(path) {
    return checked.test(path);
}

/**
 * The version every build carries.
 * @param {string} props the text of Directory.Build.props
 * @returns {string | null}
 */
export function builtVersion(props) {
    return /<Version>([^<]+)<\/Version>/.exec(props)?.[1] ?? null;
}

/**
 * The versions a text gives the image, null for one it leaves out.
 * @param {string} text
 * @returns {Array<{line: number, version: string | null}>}
 */
export function imageVersions(text) {
    return text
        .split(/\r?\n/)
        .flatMap((line, index) => [...line.matchAll(named)].map(([, tag, label]) => ({ line: index + 1, version: tag ?? label ?? null })));
}

function main() {
    const built = builtVersion(read("Directory.Build.props") ?? "");
    const problems = built === null ? ["Directory.Build.props:1: no version"] : [];
    for (const path of trackedFiles().filter(isChecked)) {
        const found = imageVersions(read(path) ?? "");
        if (found.length === 0 && required.includes(path)) {
            problems.push(`${path}:1: does not say the image's version`);
        }
        for (const { line, version } of found) {
            if (version !== built) {
                problems.push(`${path}:${line}: the image is ${version ?? "without a version"}, but Directory.Build.props says ${built}`);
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
