import assert from "node:assert/strict";
import { test } from "node:test";
import { builtVersion, imageVersions, isChecked } from "../../scripts/version-guards.mjs";

// The image's version is found wherever it is written by hand, on its line,
// and an image named without one is found as such. A form the guard did not
// know would leave a plant on the version before, or on whatever "latest" is.
test("the image's version is found however it is written", () => {
    for (const [given, version] of [
        ["    image: ghcr.io/neolympia/datarelay:1.2.3", "1.2.3"],
        ["COPY --from=ghcr.io/neolympia/datarelay:1.2.3 /app/DataRelay /app/DataRelay", "1.2.3"],
        ["Pull `ghcr.io/neolympia/datarelay:1.2.3-rc.1`.", "1.2.3-rc.1"],
        ["It is ghcr.io/neolympia/datarelay:1.2.3.", "1.2.3"],
        ["FROM ghcr.io/neolympia/datarelay:latest", "latest"],
        ["FROM ghcr.io/neolympia/datarelay", null],
        ['      org.opencontainers.image.version="1.2.3" \\', "1.2.3"],
        ["LABEL org.opencontainers.image.version=1.2.3 \\", "1.2.3"],
        ['LABEL org.opencontainers.image.version=""', ""],
    ]) {
        assert.deepEqual(imageVersions(`# first\n${given}\n`), [{ line: 2, version }], given);
    }
});

// The version compared with is the one the build reads. Read from elsewhere,
// or not found and taken for none, the guard would agree with anything.
test("the version is the one of the build's properties", () => {
    assert.equal(builtVersion("<Project>\n  <PropertyGroup>\n    <Version>1.2.3</Version>\n  </PropertyGroup>\n</Project>"), "1.2.3");
    assert.equal(builtVersion("<LangVersion>latest</LangVersion>"), null);
});

// What a person copies a command from is read, the changelog is not: it names
// the versions before, and holding it to the last one would falsify it.
test("the guides are read and the changelog is not", () => {
    for (const path of ["compose.yaml", "Dockerfile", "README.md", "docs/container.md"]) {
        assert.equal(isChecked(path), true, path);
    }
    for (const path of ["CHANGELOG.md", "tests/scripts/version-guards.test.mjs", "Directory.Build.props"]) {
        assert.equal(isChecked(path), false, path);
    }
});
