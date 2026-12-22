import assert from "node:assert/strict";
import { test } from "node:test";
import { suppressionsWithoutReason } from "../../scripts/suppression-guards.mjs";

const lines = (text) => suppressionsWithoutReason(text).map((each) => each.line);

// A suppression passes only when it names one rule and gives its reason where
// it stands, whichever way it is written. Without it, a warning switched off
// for a reason long gone would go on hiding the next mistake.
test("a suppression names its rule and its reason", () => {
    for (const given of [
        "#pragma warning disable CA2000 // The client disposes it",
        '[SuppressMessage("Design", "CA1031:x", Justification = "It [ends] and says so.")]',
        '[SuppressMessage(\n    "Design",\n    "CA1031",\n    Justification = "It ends.")]',
        "// eslint-disable-next-line react-hooks/exhaustive-deps -- built once",
        "// @ts-expect-error the library types it wrong",
    ]) {
        assert.deepEqual(lines(given), [], given);
    }
    for (const missing of [
        "#pragma warning disable",
        "#pragma warning disable CA2000",
        "#pragma warning disable CA2000 //",
        "#pragma warning disable CA2000, CA1031 // Two at once",
        '[SuppressMessage("Design", "CA1031:x")]',
        '[SuppressMessage("Design", "CA1031:x", Justification = "")]',
        "/* eslint-disable */",
        "// eslint-disable-next-line react-hooks/exhaustive-deps",
        "// @ts-ignore because",
        "// @ts-expect-error",
    ]) {
        assert.deepEqual(lines(`first\n${missing}`), [2], missing);
    }
});
