#!/usr/bin/env bash
# Which lines of the product the tests run, module by module, for both the
# .NET code and the page. It is a map of what no test touches, read by a
# person; nothing fails on a percentage, since chasing one breeds tests that
# run code without checking it.
#
# Usage: scripts/coverage.sh

set -uo pipefail
cd "$(dirname "$0")/.."

out="$(mktemp -d "${TMPDIR:-/tmp}/datarelay-coverage.XXXXXX")"
export DOTNET_CLI_UI_LANGUAGE=en DOTNET_NOLOGO=1

# run <name> <log> <command...>
# On CI the tools colour their output, so a line starts with an escape code
# rather than the word the filters look for; the codes leave the log before
# anything reads it. A failure shows what failed here too, since in CI nobody
# can open the folder afterwards.
run() {
    local name="$1" log="$2"
    shift 2
    local status=0
    "$@" >"$log" 2>&1 || status=$?
    sed -i -E 's/\x1b\[[0-9;]*[A-Za-z]//g' "$log"
    [[ "$status" -eq 0 ]] && return
    echo "$name failed:"
    grep -E -A6 '^\s*failed |error [A-Z]+[0-9]+|FAIL|AssertionError' "$log" | cut -c1-240 | head -60 || tail -60 "$log"
    exit 1
}

run build "$out/build.log" dotnet build -c Release
run tests "$out/dotnet.log" dotnet test -c Release --no-build --coverage --coverage-output-format cobertura \
    --results-directory "$out/dotnet"
grep -E '^\s+(total|failed):' "$out/dotnet.log" | awk '{ t[$1] += $2 } END { printf ".NET tests: %d run, %d failed\n", t["total:"], t["failed:"] }'

# Each test project writes its own report, and several cover the same
# assembly: a line counts as run if any test ran it.
# The installer from python.org names the interpreter python on Windows, and
# the python3 found there is a shortcut to the Store that runs nothing.
for python in python3 python ""; do
    [[ -n "$python" ]] && "$python" -c '' >/dev/null 2>&1 && break
done
[[ -n "$python" ]] || { echo "Python 3 is needed for the .NET summary"; exit 1; }
"$python" - "$out/dotnet" <<'EOF' | tee "$out/dotnet-summary.txt"
import collections, glob, os, sys, xml.etree.ElementTree as ET

hits = collections.defaultdict(bool)
for report in glob.glob(os.path.join(sys.argv[1], "**", "*.cobertura.xml"), recursive=True):
    for package in ET.parse(report).getroot().iter("package"):
        assembly = package.get("name")
        # The studio's assembly is called plain DataRelay; the tests and what
        # they share are not the product; generated code under obj/ is the
        # compiler's, not ours.
        if not assembly.startswith("DataRelay") or assembly.endswith("Tests") or assembly == "DataRelay.Testing":
            continue
        for cls in package.iter("class"):
            source = cls.get("filename").replace("\\", "/")
            if "/obj/" in source:
                continue
            module = source.split("/src/")[-1].rsplit("/", 1)[0] if "/src/" in source else assembly
            for line in cls.iter("line"):
                key = (module, source, line.get("number"))
                hits[key] = hits[key] or int(line.get("hits")) > 0

modules = collections.defaultdict(lambda: [0, 0])
for (module, _, _), run in hits.items():
    modules[module][0] += run
    modules[module][1] += 1

total_run = sum(r for r, _ in modules.values())
total = sum(t for _, t in modules.values())
print(".NET, lines run by at least one test:")
for module, (run, lines) in sorted(modules.items()):
    print(f"  {100 * run / lines:5.1f}%  {run:5}/{lines:<5}  {module}")
print(f"  {100 * total_run / total:5.1f}%  {total_run:5}/{total:<5}  all")
EOF

web=src/DataRelay.WebStudio/web
# From the page's own folder, as npm runs it: the folders named in
# vite.config.ts start from the one vitest runs in.
run "page tests" "$out/web.log" npm test --prefix "$web" -- --coverage --coverage.reporter=text-summary
{
    echo "Page, $(grep -E '^\s+Tests\s+' "$out/web.log" | tail -1 | sed -E 's/^\s+//'):"
    grep -E "^(Statements|Branches|Functions|Lines)" "$out/web.log" | sed 's/^/  /'
} | tee "$out/web-summary.txt"

# In GitHub Actions the summary also goes on the run's page.
if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
    { echo '```'; cat "$out/dotnet-summary.txt" "$out/web-summary.txt"; echo '```'; } >>"$GITHUB_STEP_SUMMARY"
fi
echo "reports: $out"
