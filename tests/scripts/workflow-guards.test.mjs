import assert from "node:assert/strict";
import { test } from "node:test";
import { expressionsInScripts, isChecked } from "../../scripts/workflow-guards.mjs";

// An expression inside a script is refused however YAML lets the script be
// written, on the line where it stands. A form the guard did not know would
// let a branch or a title chosen by a stranger run as a command.
test("an expression inside a script is refused", () => {
    for (const [given, line] of [
        ["- run: echo ${{ github.ref_name }}", 1],
        ["- name: Tag\n  run: echo ${{ github.ref_name }}", 2],
        ["- run: |\n    echo one\n\n    echo ${{ github.head_ref }}", 4],
        ["- run: >-\n    echo\n    ${{ github.head_ref }}", 3],
        ["- run: echo\n    ${{ github.head_ref }}", 2],
        ['- "run": "echo ${{ github.head_ref }}"', 1],
        ["- { name: Tag, run: 'echo ${{ github.head_ref }}' }", 1],
        ["- run: |\r\n    echo ${{ github.head_ref }}\r\n", 2],
        ["- uses: actions/github-script@v8\n  with:\n    script: |\n      core.info('${{ github.head_ref }}')", 4],
    ]) {
        assert.deepEqual(expressionsInScripts(given), [line], given);
    }
});

// Outside a script an expression is a value, and passing it through env is
// the way the guard asks for. Refusing it there would leave no way to hand a
// script anything, and the guard would be loosened.
test("an expression outside a script passes", () => {
    for (const given of [
        "- env:\n    TAG: ${{ github.ref_name }}\n  run: echo \"$TAG\"",
        "- run: |\n    echo \"$TAG\"\n  env:\n    TAG: ${{ github.ref_name }}",
        "- run: echo one\n- name: ${{ matrix.language }}",
        "runs-on: ${{ matrix.os }}",
        "- run: echo \"${TAG#v}\"",
    ]) {
        assert.deepEqual(expressionsInScripts(given), [], given);
    }
});

// The guard reads every workflow and every action of our own, with either
// extension GitHub takes. One left out could hold what the others may not.
test("every workflow and action is read", () => {
    for (const path of [".github/workflows/ci.yml", ".github/workflows/ci.yaml", ".github/actions/setup/action.yml", "action.yaml"]) {
        assert.ok(isChecked(path), path);
    }
    for (const path of ["compose.yaml", ".github/dependabot.yml", "docs/transaction.yml"]) {
        assert.ok(!isChecked(path), path);
    }
});
