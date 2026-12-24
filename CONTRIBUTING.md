# Contributing to DataRelay

Thank you for wanting to help. DataRelay sits between PLCs and SQL Server on
real machines, so a change is judged first by whether it keeps the plant
safe and the audit trail true, and only then by anything else. This page
says how to get a change in; the rules it summarises are written in full in
[`AGENTS.md`](AGENTS.md), which is also what coding assistants read.

## Before you start

- **A defect**: open an issue with the version, the operating system, the
  PLC and the SQL Server, and what happened against what you expected. The
  process logs put aliases in place of the plant's names, but not of the
  PLC's tags: read them before attaching them.
- **A vulnerability**: never in a public issue; see
  [`SECURITY.md`](SECURITY.md).
- **A feature or a larger change**: open an issue first and describe the
  need; [`ROADMAP.md`](ROADMAP.md) lists what is already planned. A new
  controller, protocol, database provider or probe is welcome,
  and is a project of its own (see *Where things go*); a change to how a
  run behaves when something fails is a product decision and is discussed
  before any code.

## Setting up

You need:

- the .NET SDK pinned in `global.json` (or a later feature band);
- Node.js 26, for the page;
- bash 5: on Windows, Git Bash (in PowerShell, `bash` may resolve to WSL
  instead).

Clone the repository and run every check once:

```bash
scripts/check.sh
```

The first run restores the NuGet packages, installs the page's npm
packages and the browsers for the browser tests, so it takes longer than
the next ones. To run the studio from your build, see
[Build and run](docs/getting-started.md#build-and-run). Everybody taking part
follows the [code of conduct](CODE_OF_CONDUCT.md).

## Checks

`scripts/check.sh` is the gate, in CI and before a pull request. It prints one line per
check and, when one fails, the failing test or error with file and line;
the full output stays in the folder it prints at the end. Parts of it:

```bash
scripts/check.sh dotnet     # .NET build and tests
scripts/check.sh web        # the page and the controllers' scripts for it
scripts/check.sh guards     # the guards over the repository's text
scripts/check.sh browser    # the page in Chromium and Firefox against the real studio
```

Run the whole of it before you open a pull request, and read its output
unfiltered.

Some integration tests need real equipment and are skipped without it, as
in CI:

- **SQL Server**: `DATARELAY_TEST_SQL_CONNECTION` holds a connection string
  whose login may create and drop databases, with TCP turned on in that SQL
  Server (shared memory is not used); each test class works in a database of
  its own and drops it.
- **OPC UA**: `DATARELAY_TEST_OPCUA_ENDPOINT` names an S7-1500's OPC UA server
  carrying the data blocks of
  `tests/DataRelay.Engine.SmokeTests/BenchTags.cs` and accepting anonymous
  clients. DataRelay has no simulated PLC of its own on purpose: it would
  test the engine against our own reading of the PLC.
- **A full disk**: these tests make a small volume of their own and need an
  administrator (root on Linux); in CI only the Windows job has one.

If your change touches the PLC or the database and you could not run these,
say so in the pull request.

## Where things go

- [`docs/layout.md`](docs/layout.md) says where each project and module sits
  and what it holds: read the row of the part you change.
  [`docs/architecture.md`](docs/architecture.md) says how the parts work
  together.
- The glossary in [`AGENTS.md`](AGENTS.md) gives one name per thing. Use
  those words in code, page and documents; a synonym is a defect.
- A controller, a protocol, a bridge between the two, a database provider,
  a device probe or a probe's bridge is a project named by its place
  (`DataRelay.Protocols.X`, `DataRelay.Databases.X`, …), one line in
  `EngineSetup` and one project reference. Nothing else names it.
- The borders between modules are held by `DataRelay.Architecture.Tests`. A
  new dependency between modules is a design change: it is a line in the map
  of `ModuleMapTests`, with its reason, and is discussed in the pull
  request.
- Some folders have rules of their own, in a `CLAUDE.md` beside the code
  (`src/DataRelay.WebStudio/web/`, `src/DataRelay.Engine/Runtime/`).
- Earlier file formats are not kept compatible.

## Code

- Analyzer warnings are errors, and so are unused code, unused usings and
  values never read. APIs banned in `src/` are listed with their reasons in
  `src/BannedSymbols.txt`.
- Comments are in English, short, and say **why**, never who decided or in
  which change; a guard checks it.
- One type per file, each type doing one thing.
- Common build properties are in `Directory.Build.props`, package versions
  in `Directory.Packages.props` (central package management); ESLint and
  knip check the page.
- A change that neither fixes a defect nor adds a feature needs one
  sentence saying what it makes better: correct before held by the types,
  before one thing fewer, before clearer, before shorter, before lighter.
  The full list, with what does not count, is in [`AGENTS.md`](AGENTS.md).

## Tests

- Every test has a comment right above it with the whole rule it holds and
  the risk it avoids; a guard checks that it is there.
- A test that proves a defence is also tried the other way round: remove
  the defence, watch the test fail, put it back. Say in the pull request
  that you did.
- A failing test is right until the rule is changed on purpose. Changing a
  rule means changing the code, the test and its comment together, and
  saying so in the pull request.
- No test is switched off. Skipping is allowed only where the check cannot
  apply (no equipment, wrong operating system), with `Assert.SkipWhen` or
  `test.skipIf`.

## Commits and pull requests

- One concern per pull request. Whatever your change makes useless (code,
  settings, files, documents) goes in the same change.
- Commit messages say what the change does and why, in a short first line
  (`Answer 404 for an unknown API route instead of the page`) and, when
  needed, a body.
- In the pull request say what you verified and how (which checks, which
  equipment), and what you could not verify.
- CI runs `scripts/check.sh` on Linux and on Windows, and builds and starts
  the container image; a pull request is merged only when it is green and
  reviewed. Read your whole diff before asking for a review.

## Licence

DataRelay is distributed under the [Apache License 2.0](LICENSE). By
contributing you agree that your contribution is licensed under the same
terms, as section 5 of the licence states; there is no separate agreement
to sign. A new dependency must have a permissive licence: the build fails
on one it does not recognise until a person has read it.
