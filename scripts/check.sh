#!/usr/bin/env bash
# Every check the repository has, with one line per check when it passes and
# only what went wrong when it does not. The full output of each step is kept
# in a folder printed at the end, for when the summary is not enough.
#
# Usage: scripts/check.sh            everything
#        scripts/check.sh dotnet     only the .NET build and tests
#        scripts/check.sh web        only the page and the controllers' scripts for it
#        scripts/check.sh guards     only the guards over the repository's text
#        scripts/check.sh browser    only the page in the browsers, with the builds it needs
#
# CHECK_SKIP_TESTS=1 leaves out the two test suites, for CI, where
# scripts/coverage.sh runs them once while recording coverage.
#
# The exit code is non-zero if any check failed, so the script can gate a
# commit or a CI job; a summary that hides a failure is worse than none.
#
# Each line carries its step's duration, and times.tsv in the logs folder
# keeps them in milliseconds for comparing runs. The clock is bash 5's
# EPOCHREALTIME.

set -uo pipefail
cd "$(dirname "$0")/.."

only="${1:-all}"
case "$only" in
    all | dotnet | web | guards | browser) ;;
    *)
        echo "usage: scripts/check.sh [all|dotnet|web|guards|browser]" >&2
        exit 2
        ;;
esac
logs="$(mktemp -d "${TMPDIR:-/tmp}/datarelay-check.XXXXXX")"
failed=0
started="${EPOCHREALTIME/[.,]/}"

# English output is what the filters below read; the localised messages
# change wording between SDK versions.
export DOTNET_CLI_UI_LANGUAGE=en
export DOTNET_NOLOGO=1

# step <name> <what to show on failure> <command...>
# The filter is a grep pattern picking the useful lines out of the log; when
# it matches nothing, the tail of the log is shown instead, so a failure is
# never reported without a reason.
step() {
    local name="$1" filter="$2"
    shift 2
    local log="$logs/$name.log"

    # On CI the tools colour their output, and an escape code in front of a
    # word hides it from the filters.
    local status=0 start
    start="$(now_ms)"
    "$@" >"$log" 2>&1 || status=$?
    local took=$(($(now_ms) - start))
    printf '%s\t%d\n' "$name" "$took" >>"$logs/times.tsv"
    sed -i -E 's/\x1b\[[0-9;]*[A-Za-z]//g' "$log"

    if [[ "$status" -eq 0 ]]; then
        printf 'ok    %-16s %s%s\n' "$name" "$(seconds "$took")" "$(summary "$log")" | report "$name"
        return
    fi

    touch "$logs/$name.failed"
    {
        printf 'FAIL  %-16s %s\n' "$name" "$(seconds "$took")"
        if ! grep -E -A8 "$filter" "$log" | once | tidy | head -60 | grep .; then
            tail -30 "$log" | tidy
        fi
    } | report "$name"
}

# skip <name> <why>
skip() {
    printf 'skip  %-16s (%s)\n' "$1" "$2" | report "$1"
}

# What a step has to say goes to a file of its own, renamed into place once
# written, so the lines can be shown in a fixed order while the steps run
# side by side and none is ever read half written.
report() {
    cat >"$logs/$1.part"
    mv "$logs/$1.part" "$logs/$1.out"
}

# Prints each step's report in the order named, as soon as the ones before
# it are out. A step that has not reported once nothing runs any more was
# never started, such as an install that was not needed.
show_in_order() {
    local name
    for name in "$@"; do
        while [[ ! -f "$logs/$name.out" ]] && running; do
            sleep 0.5
        done
        if [[ -f "$logs/$name.out" ]]; then
            cat "$logs/$name.out"
        fi
    done
}

pids=()

# Background jobs ignore Ctrl+C in a script, so it would leave the test
# suite and the browsers' studio running, and the next run would find the
# studio's port taken. Each job gets a process group of its own (set -m),
# and stopping the script stops those groups only: never whatever started
# the script, which may share its group.
set -m
stop_jobs() {
    trap - INT TERM
    local pid
    for pid in "${pids[@]}"; do
        kill -TERM -- "-$pid" 2>/dev/null
    done
    exit 130
}
trap stop_jobs INT TERM

background() {
    "$@" &
    pids+=("$!")
}

running() {
    local pid
    for pid in "${pids[@]}"; do
        kill -0 "$pid" 2>/dev/null && return 0
    done
    return 1
}

# Milliseconds from bash's own clock, without starting a process. The
# separator before the microseconds follows the locale, so either is dropped.
now_ms() {
    local us="${EPOCHREALTIME/[.,]/}"
    echo $((10#$us / 1000))
}

# A duration in milliseconds as seconds with one decimal, padded so the
# durations line up in a column.
seconds() {
    printf '%5d.%d s' $(($1 / 1000)) $(($1 % 1000 / 100))
}

# MSBuild prints each error where it happens and again in the closing
# summary; the second copy only pushes the rest out of the sixty lines shown.
once() {
    awk '/: (error|warning) [A-Z]+[0-9]+/ { key = $0; sub(/^[ \t]+/, "", key); if (seen[key]++) next } 1'
}

# Frames inside the framework and the runner's progress lines say nothing
# about our code, and a record printed whole can run to thousands of
# characters: both are cut before they reach the reader.
tidy() {
    grep -v -E '^\s+at (System|Microsoft|Xunit)\.|^\s*\[\+[0-9]' | cut -c1-240 | sed 's/^/      /'
}

# dotnet list package exits zero even when it finds a vulnerable package,
# so the verdict is read from what it prints.
vulnerable_packages() {
    local report
    report="$(dotnet list package --vulnerable --include-transitive 2>&1)" || { echo "$report"; return 1; }
    echo "$report"
    ! grep -q "has the following vulnerable packages" <<<"$report"
}

# The counts worth seeing on success, from whichever runner wrote the log.
summary() {
    local counts
    counts="$(grep -E '^\s+(total|failed|skipped): ' "$1" | awk '{ t[$1] += $2 } END { if (t["total:"]) printf "%d tests, %d failed, %d skipped", t["total:"], t["failed:"], t["skipped:"] }')"
    [[ -z "$counts" ]] && counts="$(grep -E '^\s+Tests\s+' "$1" | tail -1 | sed -E 's/^\s+Tests\s+//')"
    [[ -z "$counts" ]] && counts="$(grep -E '^\s+[0-9]+ (passed|failed|skipped)' "$1" | sed -E 's/^\s+//; s/ \(.*//' | paste -sd, - | sed 's/,/, /g')"
    [[ -n "$counts" ]] && printf '  (%s)' "$counts"
}

web=src/DataRelay.WebStudio/web

# The page's advisories of moderate severity or more, all but those listed
# here, each with no corrected release yet; one leaves this list when its
# correction is out. GHSA-fc5q-39xc-vjpf: picomatch up to 4.0.7, the latest,
# reached only by the tools that build and test the page (vite, vitest,
# knip), never by what is installed.
web_vulnerable() {
    # npm audit exits 1 whenever it lists anything, waived or not; an audit
    # that could not run answers with its error in place of the report.
    { npm audit --prefix "$web" --json || true; } | node -e '
        const waived = new Set(["GHSA-fc5q-39xc-vjpf"]);
        const levels = ["moderate", "high", "critical"];
        const report = JSON.parse(require("fs").readFileSync(0, "utf8"));
        if (!report.vulnerabilities) {
            console.log(`Severity: unknown, npm audit gave no report: ${report.message ?? "no reason given"}`);
            process.exit(1);
        }
        const found = Object.values(report.vulnerabilities)
            .flatMap((entry) => entry.via.filter((via) => typeof via === "object"))
            .filter((via) => levels.includes(via.severity) && !waived.has(via.url.split("/").pop()));
        for (const via of new Map(found.map((via) => [via.url, via])).values()) {
            console.log(`Severity: ${via.severity} ${via.name}: ${via.title} ${via.url}`);
        }
        process.exit(found.length === 0 ? 0 : 1);
    '
}

dotnet_build() {
    step build 'error [A-Z]+[0-9]+' dotnet build -c Release
}

# npm writes its own copy of the lock into node_modules: when the project's
# is newer, the packages installed are not the ones the lock asks for.
web_build() {
    if [[ ! -f "$web/node_modules/.package-lock.json" || "$web/package-lock.json" -nt "$web/node_modules/.package-lock.json" ]]; then
        step web-install 'npm error' npm ci --prefix "$web"
    fi
    step web-build 'error TS|Error:' npm run build --prefix "$web"
}

web_checks() {
    # eslint-suppressions.json lists the findings accepted on purpose; any
    # other fails here.
    step web-lint 'error' npm run lint --prefix "$web"
    # Prettier names each file it would write otherwise; npm run format writes them.
    step web-format '\[warn\]' npm run format-check --prefix "$web"
    # knip's fast parser reserves one 6 GiB buffer: on Windows it counts in full
    # against the memory the system may commit, and beside the other checks the
    # allocation sometimes fails. The plain parser takes the same time here.
    KNIP_DISABLE_RAW_TRANSFER=1 step web-unused 'Unused|Unlisted|Unresolved' npm run knip --prefix "$web"
    step web-vulnerable 'Severity' web_vulnerable
    if [[ -n "${CHECK_SKIP_TESTS:-}" ]]; then
        skip web-tests CHECK_SKIP_TESTS
    else
        step web-tests 'FAIL|AssertionError|Error:' npm test --prefix "$web"
    fi
}

dotnet_tests() {
    # Tests after a failed build would run the previous build's binaries and
    # report a pass that means nothing.
    if [[ -n "${CHECK_SKIP_TESTS:-}" ]]; then
        skip tests CHECK_SKIP_TESTS
    elif [[ -f "$logs/build.failed" ]]; then
        skip tests "the build failed"
    else
        step tests '^failed |error [A-Z]+[0-9]+' dotnet test -c Release --no-build
    fi
}

# After the build: dotnet format reads the projects through MSBuild, which
# writes into the same obj folders as a build running beside it.
dotnet_checks() {
    # Whitespace only: the other parts of dotnet format rewrite statements,
    # and those never happen unattended here.
    step format 'WHITESPACE' dotnet format whitespace --verify-no-changes
    step vulnerable 'vulnerable packages|error' vulnerable_packages
}

# The page in Chromium and Firefox against the real studio, so it needs both
# builds. These tests record no coverage, so CHECK_SKIP_TESTS leaves them in.
browser_checks() {
    if [[ -f "$logs/build.failed" || -f "$logs/web-build.failed" ]]; then
        skip browser "a build failed"
        return
    fi
    # Quick when the browsers are already there. On CI the system libraries
    # they need are installed too, which asks for root.
    step browser-install 'Error|error' npm run browser-install --prefix "$web" -- ${CI:+--with-deps} chromium firefox
    step browser '✘|[0-9]+\) \[|Error:' npm run browser --prefix "$web"
}

guards() {
    step guard-tests '^not ok|AssertionError|Error' node --test 'tests/scripts/*.test.mjs'
    step comments ':[0-9]+: ' node scripts/comment-guards.mjs
    step tests-commented ':[0-9]+: ' node scripts/test-guards.mjs
    step documents ':[0-9]+: ' node scripts/doc-guards.mjs
    step leftovers ':[0-9]+: ' node scripts/leftover-guards.mjs
    step pieces ':[0-9]+: ' node scripts/piece-guards.mjs
    step suppressions ':[0-9]+: ' node scripts/suppression-guards.mjs
    step workflows ':[0-9]+: ' node scripts/workflow-guards.mjs
    step versions ':[0-9]+: ' node scripts/version-guards.mjs
}

# Everything after the .NET build. The browsers take longer than all the rest
# together and share nothing with it (the tests' studios listen on ports of
# their own), so the rest runs beside them, one step at a time: with both test
# suites and the other checks at once, a computer with few cores starves
# whatever waits on a clock (a database's sign-in, a test worker's start).
dotnet_side() {
    dotnet_build
    if [[ "$only" == all || "$only" == browser ]]; then
        browser_checks &
    fi
    if [[ "$only" == all || "$only" == dotnet ]]; then
        dotnet_checks
        while [[ -n "$web_side" && ! -f "$logs/web-tests.out" ]] && kill -0 "$web_side" 2>/dev/null; do
            sleep 0.5
        done
        dotnet_tests
    fi
    wait
}

has() {
    local part
    for part in "$@"; do
        [[ "$only" == "$part" ]] && return 0
    done
    return 1
}

# The order the lines are printed in, whatever order the steps end in.
order=()
has all web browser && order+=(web-build)
has all web && order+=(web-lint web-format web-unused web-vulnerable web-tests)
has all dotnet browser && order+=(build)
has all dotnet && order+=(tests format vulnerable)
has all browser && order+=(browser-install browser)
has all guards && order+=(guard-tests comments tests-commented documents leftovers pieces suppressions workflows versions)

# The page first, alone: its checks and the browser need it, and the .NET
# build lists what is in wwwroot for the studio to serve in Development,
# finding nothing if the page is not built yet.
has all web browser && web_build
# The install runs only when the packages are out of date; a step that never
# reports would hold back every line after it until the end.
if [[ -f "$logs/web-install.out" ]]; then
    order=(web-install "${order[@]}")
fi
# The process of the page's checks, whose tests the .NET ones wait for.
web_side=
has all web && background web_checks && web_side="${pids[-1]}"
has all guards && background guards
has all dotnet browser && background dotnet_side
show_in_order "${order[@]}"
wait
compgen -G "$logs/*.failed" >/dev/null && failed=1

# Not a check: a report. Changing an existing test is sometimes right, but
# it must be seen, since a test bent to pass protects nothing; so every run
# says which existing test files changed since the last push, and names the
# tests that are no longer there under the same name.
changed_tests() {
    local base
    base="$(git rev-parse --verify -q '@{upstream}')" || return 0
    local pattern='public (async Task|void) [A-Za-z0-9_]+\(|\bit\("[^"]+"'
    local paths=(tests src/DataRelay.WebStudio/web/src)
    local changed
    changed="$(git diff --name-only --diff-filter=MD "$base" -- "${paths[@]}" | grep -E '\.test\.ts$|Tests?\.cs$' | wc -l)"
    local gone
    gone="$(LC_ALL=C comm -23 \
        <(git grep -h -o -E "$pattern" "$base" -- "${paths[@]}" | sed -E 's/^[^:]*://' | LC_ALL=C sort -u) \
        <(git grep -h -o -E "$pattern" -- "${paths[@]}" | LC_ALL=C sort -u))"
    [[ "$changed" -eq 0 && -z "$gone" ]] && return 0
    printf 'note  tests  (%d existing test file(s) changed since the last push)\n' "$changed"
    [[ -n "$gone" ]] && sed -E 's/^public (async Task|void) //; s/\($//; s/^it\("//; s/"$//; s/^/      gone or renamed: /' <<<"$gone"
    return 0
}

[[ "$only" == all ]] && changed_tests

printf 'total %-16s %s\n' '' "$(seconds $(($(now_ms) - 10#$started / 1000)))"
echo "logs: $logs"
exit "$failed"
