import assert from "node:assert/strict";
import { test } from "node:test";
import { citedPaths, exists, isRepositoryPath } from "../../scripts/doc-guards.mjs";

const tracked = new Set([
  "AGENTS.md",
  "docs",
  "docs/guide.md",
  "scripts",
  "scripts/check.sh",
  "src",
  "src/DataRelay.Engine",
  "src/DataRelay.Engine/Runtime",
  "src/DataRelay.Engine/Runtime/CLAUDE.md",
]);
const names = new Set([...tracked].map((path) => path.split("/").at(-1)));

/**
 * The cited paths of a document that the guard reports as missing.
 * @param {string} text
 * @param {string} document
 */
function missing(text, document = "AGENTS.md") {
  return citedPaths(text)
    .filter(({ path }) => isRepositoryPath(path, names) && !exists(path, document, tracked))
    .map(({ line, path }) => `${line}: ${path}`);
}

// Rule: a path a document cites in backticks that starts in the repository
// and leads nowhere is found, with its line: a file or a folder renamed or
// removed, from the root or from the document's own folder. Risk: a reader
// follows a stale path, finds nothing, and stops trusting the document.
test("A cited path that does not exist is found", () => {
  assert.deepEqual(missing("Run `scripts/old.sh` first.\n"), ["1: scripts/old.sh"]);
  assert.deepEqual(missing("a\nSee `docs/gone.md` and `src/DataRelay.Studio/`.\n"), ["2: docs/gone.md", "2: src/DataRelay.Studio"]);
  assert.deepEqual(missing("See `docs/other.md`.\n", "docs/guide.md"), ["1: docs/other.md"]);
});

// Rule: a cited path that exists passes, whether written from the root, from
// the document's folder, with a trailing slash, or as the end of a tracked
// path, as a layout table names what sits inside a folder it already named.
// Risk: a guard that cries wolf gets switched off.
test("A cited path that exists passes", () => {
  assert.deepEqual(missing("`scripts/check.sh`, `src/DataRelay.Engine/`, `AGENTS.md`\n"), []);
  assert.deepEqual(missing("`guide.md`\n", "docs/guide.md"), []);
  assert.deepEqual(missing("`Runtime/CLAUDE.md`\n"), []);
});

// Rule: what is not a path of the repository is not checked: a web route or
// a system folder, a placeholder, a pattern, a command, a path in another
// repository or outside this one, a file the program writes while it runs,
// a type name, and anything inside a fenced code block. Risk: the guard
// demands that runtime files or other projects' documents be committed here.
test("What is not a path of the repository is left alone", () => {
  assert.deepEqual(missing("`/api/users`, `/tmp`, `<data folder>/credential.env`, `**/*.cs`\n"), []);
  assert.deepEqual(missing("`node scripts/x.mjs`, `../OtherProject/src`, `Sibling/docs/spec.md`\n"), []);
  assert.deepEqual(missing("`users.json`, `trusted/certs`, `System.Net`, `.json`\n"), []);
  assert.deepEqual(missing("```bash\ncat `scripts/gone.sh`\n```\n"), []);
});
