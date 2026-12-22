import assert from "node:assert/strict";
import { test } from "node:test";
import { canShow, composedKeys, keyUses, namedVariables, readVariables, referenceKeys } from "../../scripts/leftover-guards.mjs";

/**
 * The variables a text names that the guard reports as read by no code.
 * @param {string} text
 * @param {string} code
 */
function unread(text, code) {
  const read = new Set(readVariables(code));
  return namedVariables(text)
    .filter(({ name }) => !read.has(name))
    .map(({ line, name }) => `${line}: ${name}`);
}

/**
 * The keys of a reference language that the guard reports as shown by
 * nothing.
 * @param {string} reference
 * @param {string} source
 */
function unshown(reference, source) {
  const uses = keyUses(source);
  return referenceKeys(reference)
    .filter(({ key }) => !uses.has(key))
    .map(({ line, key }) => `${line}: ${key}`);
}

// Rule: a variable a text names that no code reads, neither as a string
// nor from process.env, is found with its line; the family's bare prefix
// read as a string covers nothing. Risk: an operator sets a variable the
// guide still documents, and DataRelay silently ignores it.
test("A variable no code reads is found", () => {
  const code = 'const string Variable = "DATARELAY_PORT";';
  assert.deepEqual(unread("Set `DATARELAY_OLD` first.\n", code), ["1: DATARELAY_OLD"]);
  assert.deepEqual(unread("a\nEnvironment=DATARELAY_PORT=5100 DATARELAY_GONE=1\n", code), ["2: DATARELAY_GONE"]);
  assert.deepEqual(unread("DATARELAY_PORTS\n", code), ["1: DATARELAY_PORTS"]);
  assert.deepEqual(unread("DATARELAY_OLD\n", 'AddEnvironmentVariables("DATARELAY_");'), ["1: DATARELAY_OLD"]);
});

// Rule: a variable passes when code reads it, as a string in C# or from
// process.env; the family as a whole (DATARELAY_*) names no variable, and a
// variable that only starts with one code reads is not read. Risk: a guard
// that cries over every mention of the family is switched off, and one that
// took a name for a prefix would let a variable nobody reads pass.
test("A variable code reads passes", () => {
  const code = 'Port = "DATARELAY_PORT";\nconst endpoint = process.env.DATARELAY_TEST_OPCUA_ENDPOINT;';
  assert.deepEqual(unread("`DATARELAY_PORT`, DATARELAY_PORT_EXTRA\n", code), ["1: DATARELAY_PORT_EXTRA"]);
  assert.deepEqual(unread("DATARELAY_TEST_OPCUA_ENDPOINT and the other `DATARELAY_*` values\n", code), []);
});

// Rule: a key of the reference language that no source writes out whole is
// found with its line, even when a template could build it. Risk: a text
// left behind by a removed feature is translated and kept in six languages
// for ever, kept alive by a template that merely looks like it.
test("A key nothing shows is found", () => {
  const reference = 'const en = {\n  "app.title": "DataRelay",\n  "users.cancel": "Cancel",\n  "dashboard.live": { one: "a", other: "b" },\n};\n';
  assert.deepEqual(unshown(reference, 't("app.title")'), ["3: users.cancel", "4: dashboard.live"]);
  assert.deepEqual(unshown(reference, "t(`role.${role}`); t(`${area}.cancel`)"), ["2: app.title", "3: users.cancel", "4: dashboard.live"]);
  assert.deepEqual(unshown('  "certificates.Title": "x",\n', "t(`certificates.${change}Title`)"), ["1: certificates.Title"]);
});

// Rule: a key passes when a source writes it out whole in any of the three
// quotes. Risk: a table of keys, which is how the page reaches a family of
// texts, is reported as leaving them behind and the guard is switched off.
test("A key written out passes", () => {
  const reference = '  "app.title": "x",\n  "role.Admin": "x",\n  "certificates.trustTitle": "x",\n  "nav.audit": "x",\n';
  const source = "t('app.title'); const roles = { Admin: \"role.Admin\" }; new Refusal(`certificates.trustTitle`); t(`nav.audit`)";
  assert.deepEqual(unshown(reference, source), []);
});

// Rule: a template that starts with a dotted prefix and holds a variable,
// anywhere in it, is a composed key and is found with its line and its text;
// a template with no variable, one that does not start with such a prefix
// (a class name, a path, a message) and a plain string are not. A key that
// starts with a variable is not found here either: its keys never appear
// whole, so the check of texts nothing shows reports them. Risk: a
// family of keys is built in a template again and a key of it left behind is
// never found; or the guard cries over ordinary templates and is switched off.
test("A key composed in a template is found", () => {
  assert.deepEqual(composedKeys("t(`role.${role}`)"), [{ line: 1, template: "`role.${role}`" }]);
  assert.deepEqual(composedKeys("a\nconst key = `start.${is}`;\nt(`certificates.${change}Title`, { x })"), [
    { line: 2, template: "`start.${is}`" },
    { line: 3, template: "`certificates.${change}Title`" },
  ]);
  assert.deepEqual(composedKeys("t(`app.title`); const a = `${card} space-y-2`; fetch(`/api/audit?${text}`); const b = `${area}.cancel`; \"role.x\""), []);
});

// Rule: a text counts as shown only from what can show it: the page's own
// sources and the server's C# under src/, which sends refusals with their
// key as their code; not the languages themselves, the page's tests, the
// browser tests or the .NET tests. Risk: a key kept alive only by its own
// translation or by a test checking it passes as used.
test("Only the page's sources and the server's code can show a text", () => {
  assert.ok(canShow("src/DataRelay.WebStudio/web/src/AuditView.tsx"));
  assert.ok(canShow("src/DataRelay.WebStudio/web/src/audit.ts"));
  assert.ok(canShow("src/DataRelay.WebStudio/Access/PasswordCheck.cs"));
  assert.ok(!canShow("src/DataRelay.WebStudio/web/src/i18n/it.ts"));
  assert.ok(!canShow("src/DataRelay.WebStudio/web/src/i18n/core.ts"));
  assert.ok(!canShow("src/DataRelay.WebStudio/web/src/audit.test.ts"));
  assert.ok(!canShow("src/DataRelay.WebStudio/web/e2e/snapshot.spec.ts"));
  assert.ok(!canShow("tests/DataRelay.WebStudio.Tests/Hosting/SnapshotApiTest.cs"));
});
