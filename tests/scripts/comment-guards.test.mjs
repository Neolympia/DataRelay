import assert from "node:assert/strict";
import { test } from "node:test";
import { processReferences } from "../../scripts/comment-guards.mjs";

/**
 * The matches found in a text, as the guard reports them.
 * @param {string} text
 * @param {string} path
 */
function found(text, path) {
  return processReferences(text, path).map((reference) => reference.match);
}

// Rule: a comment that points at the project's history instead of stating a
// reason is found, in every comment syntax the guard reads: a phase of work,
// an uncertainty or audit number, "decided by the user", a private note's
// file name, a milestone, a date. Risk: a reviewer meets a reference to notes
// they cannot read, and the reason it stands for is lost.
test("References to the project's history in comments are found", () => {
  assert.deepEqual(found("int x; // strict (decided by the user in A3)\n", "a.cs"), ["decided by the user", "A3"]);
  assert.deepEqual(found("// see V-107\n", "a.cs"), ["V-107"]);
  assert.deepEqual(found("#pragma warning disable CA2000 // (AU-001)\n", "a.cs"), ["AU-001"]);
  assert.deepEqual(found("x(); // since C4\n", "a.ts"), ["C4"]);
  assert.deepEqual(found("const a = <p />; /* docs/decisioni.md */\n", "a.tsx"), ["decisioni.md"]);
  assert.deepEqual(found("/* as in A8 */ a { }\n", "a.css"), ["A8"]);
  assert.deepEqual(found("// see audit.md and CLAUDE.local.md\n", "a.mjs"), ["audit.md", "CLAUDE.local.md"]);
  assert.deepEqual(found("# milestone C6\n", "a.sh"), ["milestone", "C6"]);
  assert.deepEqual(found("# milestone C6\n", "a.ps1"), ["milestone", "C6"]);
  assert.deepEqual(found("# milestones\n[*.cs]\n", ".editorconfig"), ["milestones"]);
  assert.deepEqual(found("<!-- as the user chose -->\n", "a.csproj"), ["as the user chose"]);
  assert.deepEqual(found("<root><!-- see V-001 --></root>\n", "a.resx"), ["V-001"]);
  assert.deepEqual(found("/// <summary>Since 19 October 2026.</summary>\n", "a.cs"), ["19 October 2026"]);
  assert.deepEqual(found("// as in A10 and M2, plan of 2026-10-26\n", "a.cs"), ["A10", "M2", "2026-10-26"]);
  assert.deepEqual(found("# see local/plans/next.md\n", "a.yaml"), ["local/plans/"]);
});

// Rule: what only looks like a reference is left alone: a code running on
// into a dash or a digit, a sign-in or PLC session, the user of the studio
// in the sense of whoever works with it, and code and string literals
// outside comments. Risk: a guard that cries wolf gets switched off, or
// bends the code around it.
test("Look-alikes and text outside comments are not found", () => {
  assert.deepEqual(found("// a range A1-B2, the file audit-2026-10.jsonl\n", "a.cs"), []);
  assert.deepEqual(found('echo ${y:-"a # milestone"}\n', "a.sh"), []);
  assert.deepEqual(found("// the session ends when the PLC drops it\n", "a.cs"), []);
  assert.deepEqual(found("// the user of the studio types a reason\n", "a.ts"), []);
  assert.deepEqual(found('var s = "(A3) // V-107"; var t = @"AU-001";\n', "a.cs"), []);
  assert.deepEqual(found("const s = `// milestone ${x}`; const r = '/* C4 */';\n", "a.ts"), []);
  assert.deepEqual(found('echo "# milestone" $#  # fine\n', "a.sh"), []);
});

// Rule: an apostrophe inside a word opens no string, so the comments after it
// are still read: in YAML, in shell, and in the text of a page written in TSX;
// neither does a verbatim interpolated string of C# hide the code after it,
// nor a closing tag of a page's markup the comment beside it, and a quote
// misread costs at most its own line. Risk: a step name such as "the
// editor's files", a "Don't" in a page or a string holding quotes that
// blinds the guard to the rest of the file.
test("An apostrophe in a word hides no comment after it", () => {
  assert.deepEqual(found("- name: Check the editor's files\n  run: x # milestone\n", "a.yml"), ["milestone"]);
  assert.deepEqual(found("echo it's\n# milestone\n", "a.sh"), ["milestone"]);
  assert.deepEqual(found("const a = <p>Don't</p>;\n// V-001\n", "a.tsx"), ["V-001"]);
  assert.deepEqual(found('const a = <a href="x">y</a>; // C4\n', "a.tsx"), ["C4"]);
  assert.deepEqual(found("const a = <p>\"x</p>;\n// V-001\n", "a.tsx"), ["V-001"]);
  assert.deepEqual(found('var s = $"{(a ? "x" : "y")}";\n// V-001\n', "a.cs"), ["V-001"]);
  assert.deepEqual(found('var s = @$"a\\"; // V-001\n', "a.cs"), ["V-001"]);
  assert.deepEqual(found("a { background: url(http://x/A1.png); }\n", "a.css"), []);
});

// Rule: who decided is found however it is phrased. Risk: "decided by
// Claude" or "chosen by the user" left in a comment.
test("Every way of naming who decided is found", () => {
  assert.deepEqual(found("// strict (decided by Claude)\n", "a.cs"), ["decided by Claude"]);
  assert.deepEqual(found("// (decided with the user)\n", "a.cs"), ["decided with the user"]);
  assert.deepEqual(found("// (chosen by the user)\n", "a.cs"), ["chosen by the user"]);
  assert.deepEqual(found("// the user's decision\n", "a.cs"), ["user's decision"]);
});

// Rule: each match carries the line it is on, counted from 1, also inside
// a comment that spans several lines and in a file with Windows line ends.
// Risk: a report that sends the reader to the wrong line.
test("Matches carry their line", () => {
  assert.deepEqual(processReferences("a\n/*\n x\n see V-001 */\n", "a.cs"), [{ line: 4, match: "V-001" }]);
  assert.deepEqual(processReferences("a\r\nb\r\n// V-001\r\n", "a.cs"), [{ line: 3, match: "V-001" }]);
});
