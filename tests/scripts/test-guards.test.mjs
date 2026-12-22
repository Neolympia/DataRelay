import assert from "node:assert/strict";
import { test } from "node:test";
import { problems } from "../../scripts/test-guards.mjs";

/**
 * The problems found in a text, as their line and the start of their message.
 * @param {string} text
 * @param {string} path
 */
function found(text, path) {
  return problems(text, path).map(({ line, problem }) => `${line}: ${problem.split(":")[0]}`);
}

const bare = "no comment with its rule above the test";

// Rule: a test with no comment right above it is found, in C# (a Fact or a
// Theory, with or without attributes after it, first in its class or after
// another member, or with a blank line between the comment and the test) and
// in the page's, the browser's and the scripts' tests (it, test, it.each,
// test.prop).
// Risk: a test whose rule nobody wrote down, changed later by someone who
// cannot tell what it was protecting.
test("A test without a comment above it is found", () => {
  assert.deepEqual(found("class A\n{\n    [Fact]\n    public void X() { }\n}\n", "tests/A.cs"), [`3: ${bare}`]);
  assert.deepEqual(found("    }\n\n    [Theory]\n    [InlineData(1)]\n    public void X(int a) { }\n", "tests/A.cs"), [`3: ${bare}`]);
  assert.deepEqual(found("    // Rule.\n\n    [Fact]\n    public void X() { }\n", "tests/A.cs"), [`3: ${bare}`]);
  assert.deepEqual(found('describe("a", () => {\n  it("b", () => {});\n});\n', "web/a.test.ts"), [`2: ${bare}`]);
  assert.deepEqual(found('});\ntest("b", () => {});\n', "tests/scripts/a.test.mjs"), [`2: ${bare}`]);
  assert.deepEqual(found('x;\nit.each([1])("b %s", () => {});\n', "web/a.test.tsx"), [`2: ${bare}`]);
  assert.deepEqual(found('x;\ntest.prop([a])("b", () => {});\n', "web/a.test.ts"), [`2: ${bare}`]);
  assert.deepEqual(found('x;\ntest("b", async ({ page }) => {});\n', "web/e2e/a.spec.ts"), [`2: ${bare}`]);
});

// Rule: a test with a comment right above it passes, whether the comment is
// written with // or /* */, and with attributes such as a Trait between the
// comment and the test; a file that is not a test file is not read, nor what
// sets the browser's tests up (test.use, test.beforeEach), nor what a test
// says of itself inside its body (test.setTimeout, test.slow). Risk: a guard
// that cries wolf gets switched off.
test("A test with a comment above it passes", () => {
  assert.deepEqual(found("    // Rule: one. Risk: two.\n    [Fact]\n    public void X() { }\n", "tests/A.cs"), []);
  assert.deepEqual(found("    // Rule.\n    [Trait(\"a\", \"b\")]\n    [Theory]\n    [InlineData(1)]\n    public void X(int a) { }\n", "tests/A.cs"), []);
  assert.deepEqual(found('/*\n * Rule.\n */\nit("b", () => {});\n', "web/a.test.ts"), []);
  assert.deepEqual(found('  // Rule.\n  it.each([1])("b %s", () => {});\n', "web/a.test.ts"), []);
  assert.deepEqual(found("[Fact]\npublic void X() { }\n", "src/A.cs"), []);
  assert.deepEqual(found('it("b", () => {});\n', "web/a.ts"), []);
  assert.deepEqual(found('x;\ntest.use({ viewport: tall });\ntest.beforeEach(async () => {});\n', "web/e2e/a.spec.ts"), []);
  assert.deepEqual(found('// Rule.\ntest("b", async () => {\n  test.setTimeout(120_000);\n  test.slow();\n});\n', "web/e2e/a.spec.ts"), []);
});

// Rule: a test switched off is found however it is done: Skip in the
// attribute, Assert.Skip, it/test/describe with skip, only, todo or fixme,
// and xit or xdescribe; skipping on a condition (Assert.SkipWhen,
// test.skipIf) is not switching off. Risk: a test that protects nothing and says so to
// nobody, or one marked only that silences every other test of its file.
test("A test switched off is found", () => {
  const off = (text, path) => found(text, path).filter((p) => p.includes("switched off"));
  assert.deepEqual(off('// R.\n[Fact(Skip = "slow")]\npublic void X() { }\n', "tests/A.cs"), ["2: switched off"]);
  assert.deepEqual(off("// R.\n[Fact]\npublic void X() { Assert.Skip(\"no\"); }\n", "tests/A.cs"), ["3: switched off"]);
  assert.deepEqual(off('// R.\nit.skip("b", () => {});\n', "web/a.test.ts"), ["2: switched off"]);
  assert.deepEqual(off('// R.\ntest.only("b", () => {});\n', "web/a.test.ts"), ["2: switched off"]);
  assert.deepEqual(off('// R.\ntest.only("b", async () => {});\n', "web/e2e/a.spec.ts"), ["2: switched off"]);
  assert.deepEqual(off('// R.\ntest.fixme("b", async () => {});\n', "web/e2e/a.spec.ts"), ["2: switched off"]);
  assert.deepEqual(off('// R.\nit.todo("b");\n', "web/a.test.ts"), ["2: switched off"]);
  assert.deepEqual(off('describe.skip("a", () => {});\n', "web/a.test.ts"), ["1: switched off"]);
  assert.deepEqual(off('xit("b", () => {});\nxdescribe("a", () => {});\n', "web/a.test.ts"), ["1: switched off", "2: switched off"]);
  assert.deepEqual(off("// R.\n[Fact]\npublic void X() { Assert.SkipWhen(OperatingSystem.IsWindows(), \"u\"); }\n", "tests/A.cs"), []);
  assert.deepEqual(off('// R.\ntest.skipIf(win)("b", () => {});\n', "web/a.test.ts"), []);
});

// Rule: a comment above a test that sends the reader to another test for its
// reason is found ("the test above", "as above", "same as before", "the
// previous test"); a comment that only uses those words otherwise is not.
// Risk: the tests are reordered or one is removed, and the reason of the
// others goes with it.
test("A comment pointing at another test is found", () => {
  const at = (comment) => found(`// ${comment}\n[Fact]\npublic void X() { }\n`, "tests/A.cs");
  assert.deepEqual(at("Same as the test above, with a date."), ["2: its comment points at another test"]);
  assert.deepEqual(at("Rule: as above."), ["2: its comment points at another test"]);
  assert.deepEqual(at("Same rule as before, for writes."), ["2: its comment points at another test"]);
  assert.deepEqual(at("The previous test, from the other side."), ["2: its comment points at another test"]);
  assert.deepEqual(at("Rule: a value above the maximum is refused."), []);
});
