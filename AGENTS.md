# Working on DataRelay

Guidance for contributors and the coding assistants they work with.

## What this is

DataRelay is an industrial edge middleware in C# (.NET 11). It runs
**transactions** between PLCs (OPC UA) and SQL Server (stored procedures),
each written as a block program, and serves a web studio to edit stations,
watch them live and read the audit trail. It is built for the EU Machinery
Regulation 2023/1230: cybersecurity, an immutable audit trail, deterministic
fail-safe behaviour, role-based access.

## Words

One name per thing, in the code, the page and the documents.

| Word | Meaning | In the code |
| --- | --- | --- |
| Station | A PLC as DataRelay sees it: one JSON document, kept in one file encrypted with the data key as it is edited (offline), and in another as it was applied (online), the only one a start runs | `StationConfig`, `StationRunner`, `StationFolder`, `OnlineFolder` |
| Version | The exact text a station was applied with, numbered, with who, when and why: one is made each time it is applied, none is ever changed, and going back to one applies it again as a new one; what tells one text of a saved file from another is its stamp, never its version | `StationVersion`, `VersionFolder`, `StationVersions`; the stamp: `StationStamp` |
| Four eyes | A saved file goes online only once a second person has approved it: one switch for every station, an owner's, off by default; going back to a version needs none | `FourEyesSwitch`, `/api/four-eyes` |
| Approval | A second person's yes to one exact saved text, named by its stamp, so another save makes it fall: given only by a person signed in who has not saved the file since the station was last applied, never through a key; applying stays an act of its own | `Approval`, `DraftApprovals`, `DraftRecord`, `DraftFolder` |
| Controller | The kind of PLC a station is, offered when the station is created; it decides how its tags are written and what types they have (`DInt`, `String`: the engine sees each as a neutral `PlcType`), whatever protocol carries them, and so far only `Siemens` is available (`Block.Member`, OPC UA quotes each name and adds the namespace); what only it knows in the page is its script for the page, run in the browser | `IController`, `IPlcTypes`, `PlcType`, `PieceCatalog`, `SiemensController`, `SiemensTypes`; the script: `IController.OpenPage`, `ControllerPage` |
| Protocol | How a station reaches its PLC, the section of its `plc` part; it carries the controller's tags and may also browse the PLC and keep certificates, and so far only OPC UA is available | `PlcConnection`, `IPlcProtocol` (in the catalog), `IPreparedProtocol` (prepared at the start), `IRunningProtocol` (at work), `PlcProtocols`, `OpcUaProtocol`, `PreparedOpcUa`, `RunningOpcUa` |
| Bridge | How one protocol carries one controller's tags, a piece of its own in the catalog: a station pairs a controller with a protocol only through one; OPC UA's are its dialects, so far the Siemens one, which only encodes | `IBridge`, `IOpcUaDialect`, `OpcUaDialects`, `SiemensDialect` |
| Provider | The kind of database a station's procedures run on, the section of its `database` part, beside the credential it connects with; a credential keeps the provider it was set for, and serves only a station on that one; the page shows each credential as the database it opens, by the same name, and says whether it answers; so far only SQL Server is available | `DatabaseConnection`, `IDatabaseProvider`, `IConnectionCheck`, `DatabaseStandings`, `PieceCatalog`, `SqlServerProvider`, `Credential`, `DatabaseCredential` |
| Probe | A way of finding out which devices there are, for a new station: what answers at an address, or what is on the cable of one of this computer's networks; it only reads, and each of the engine's calls is about one address or one network; what one controller's devices say through it is read by its bridge to that controller; a protocol tells only whether its server answers at an address; so far SNMP and PROFINET are in the catalog | `IDeviceProbe`, `IRunningProbe`, `IAddressProbing`, `ILinkProbing`, `IProbeBridge`, `FoundDevice`, `IPlcKnock` |
| Search | Going through this computer's networks, and ranges of addresses a person gives, for the devices a station can be made for: at a low pace set in one place, one search at a time shared by everybody, its results kept some minutes; each device is one however many ways it was seen, with its state | `PlcSearch`, `DeviceSearch`, `SearchRun`, `SearchScope`, `SearchPace`, `DeviceUnion`, `SearchedDevice`, `DeviceState` |
| Transaction | The unit a station is configured with: a block program (start condition, reads, procedures, writes, answer); its one abbreviation is `TX`, on a station's tile | `TransactionConfig`, `TransactionProgram`, `ProgramRunner` |
| Run | One execution of a transaction, from its start to its answer | `ProgramRun`, `RunOutcome`, `RunMetrics` |
| Start condition | What starts a run: its passing from false to true, never a condition already true; the tag a PLC raises to ask for a run is its trigger, in the examples and the guides | `ConditionConfig`, `ConditionWatch`; the error codes say `Trigger` |
| Overclock | A transaction's start condition read every 5, 10, 20 or 50 ms instead of being subscribed to; off by default | `TransactionConfig.Overclock`, `OverclockReader` |
| Answer | What a run hands back to the PLC: `Done`, `Error`, `ErrorCode`, `ErrorMessage` | `EndConfig`, `ProgramAnswer`; the error codes say `Handshake` |
| Packet | The values of a run as one JSON object, sent to and back from a stored procedure | `PacketJson` |
| Database transaction | A transaction in SQL Server's sense; always called so, never just "transaction" | |
| Snapshot | The data folder as one file, sealed with the data key and never holding it, under an optional password of its maker's: stations with who saved and approved them, whether four eyes are on, credentials, accounts with their hashes, where the audit log is copied to, DataRelay's own HTTPS and OPC UA certificates; restored at the next start. The dashboard's state sent to the page is a state snapshot, never just "snapshot" | `InstallationSnapshot`, `SnapshotContent`, `PendingRestore` |
| Key copy | The data key alone, under a password of its maker's; the other half of a full restore, put back on the page served while the key will not open or is locked, or with `DataRelay key-copy restore` | `KeyCopyFile`, `KeyCopies`, `KeyCopyCommand` |
| Handed-over key | The key that protects the data key on Linux, as DPAPI does on Windows: made outside DataRelay when installing and handed over at each start in the folder named by `$CREDENTIALS_DIRECTORY`, by systemd or to a container; only ever read | `HandedOverKeyKeeper` |
| Key passwords | The data key kept under the administrators' passwords, one slot for each administrator and owner, instead of DPAPI or the handed-over key: after a restart nothing runs until one of them unlocks it on this computer, with `DataRelay unlock` (over the local channel) or on the page; DataRelay never asks at its own console; off by default | `KeySlots`, `SlotKeeper`, `KeyUnlock`, `KeyPasswords`; the key's state says `Locked` |
| Lost key | The state of a data key that is kept but will not open: nothing is read, and the only way out is a key copy put back or a start over | `LostKey`, `LostKeyEndpoints`, `/api/lost-key` |
| Start over | What is left when the data key will not open: everything kept under it, and the key, set aside, then a new installation | `StartingOver`, `SetAsideFolder`, `StartOverCode` |
| Local channel | The way into DataRelay from the computer it runs on without a port: a named pipe on Windows, whose name is new at each start and kept in a file of the data folder, and a socket inside that folder on Linux; open in every phase of the start, `--no-web` included, to the account DataRelay runs as and the system's administrators alone; it counts as this computer | `LocalChannel`, `ChannelAddress`, `ChannelPipe`, `ChannelConnection`, `ThisComputer` |
| Alias | What a value naming the plant (station, transaction, PLC, SQL server, database, login, procedure, client address, syslog server) becomes in the process logs: `alias-` and eight hex digits, an HMAC under a key drawn from the data key; the audit log keeps the real values, sealed | `LogAliases` |
| Role | What an account may do, one role per account: a ladder from Observer to Owner, each step holding every power of those below, and the Auditor apart; whoever manages accounts reaches only those below their own | `Role`, `RoleCapabilities`, `RoleHierarchy` |
| Permission | One power given to an account on top of its role; the code says grant, since the analyzers refuse a type name ending in `Permission` | `Grant` |

## Build and test

```bash
scripts/check.sh              # everything: build, .NET tests, format, vulnerabilities, the page, the browsers, the guards; one line per check
scripts/check.sh dotnet       # .NET only
scripts/check.sh web          # the page and the controllers' scripts for it (its build also type-checks the translation keys)
scripts/check.sh guards       # the guards over the repository's text, and their tests
scripts/check.sh browser      # the page in Chromium and Firefox against the real studio (builds first)
scripts/coverage.sh           # lines run by the tests, module by module (informative, no thresholds)
```

Run the parts a change touches before every push to `main`: CI then runs the
whole of `scripts/check.sh` on Linux and on Windows, a red run is put right
before anything else, and a version tag goes only on a commit whose run is
green. Run the whole of it before opening a pull request. Read its output
unfiltered: it prints one line per check and, when one fails, the failing
test or error with file and line; the full output stays in the folder it
prints. The direct commands are `dotnet build -c Release` and
`dotnet test -c Release --no-build` (never `--nologo`: it makes the test apps
exit without running anything).

The integration tests talk to real equipment, each named by a variable and
skipped without it (as in CI). The SQL ones need a SQL Server whose login may
create and drop databases: `DATARELAY_TEST_SQL_CONNECTION` holds its
connection string (for example
`Server=localhost;Integrated Security=true;TrustServerCertificate=true`, with
TCP turned on in that SQL Server: shared memory is not used), and
each test class works in a database of its own, dropped at the end. The OPC
UA ones need an S7-1500 whose OPC UA server carries the data blocks of
`tests/DataRelay.Engine.SmokeTests/BenchTags.cs` and accepts anonymous
clients: `DATARELAY_TEST_OPCUA_ENDPOINT` names it. The tests on a full disk make
a small volume of their own (`FullVolume`: a virtual disk on Windows, a tmpfs
on Linux), which takes an administrator, root on Linux; without one they are
skipped.

On Windows the scripts run in Git Bash. In PowerShell `bash` may resolve to
WSL instead.

### Running the studio

```bash
cd src/DataRelay.WebStudio && ASPNETCORE_ENVIRONMENT=Development dotnet bin/Release/net11.0/DataRelay.dll   # :5100
```

Variables: `DATARELAY_CONFIG` (stations folder), `DATARELAY_DATA` (accounts,
keys, credentials, lockouts, closed sessions, audit log, stations' versions,
HTTPS certificate, and in `protocols/` a folder for each protocol, named as its
section is: `protocols/opcUa` holds the OPC UA certificates), `DATARELAY_TRUSTED_PROXIES`, `DATARELAY_PORT`
(the local port for plain HTTP, 5100 by default), `DATARELAY_LISTEN`
(network, HTTPS only), `DATARELAY_KEY_PAGES_ON_NETWORK` (the pages for a
locked or lost data key, also on the network; off by default),
`DATARELAY_HTTPS_CERT`/`_KEY`/`_CERT_PASSWORD`,
`DATARELAY_TEST_OPCUA_ENDPOINT` and `DATARELAY_TEST_SQL_CONNECTION` (only for
the integration tests). Ports: 5100
studio (localhost only), 5443 studio on the network; 4840 is the PLC's
OPC UA port when an endpoint names none.

## Layout

Where each project and each module of the studio sits, and what it holds,
is in `docs/layout.md`: read the row of the part you are about to change.

Some folders have a `CLAUDE.md` of their own with the rules of that part
(`src/DataRelay.WebStudio/web/`, `src/DataRelay.Engine/Runtime/`).

## Design rules

- **The engine does not know the studio.** The OPC UA integration tests
  talk to an S7-1500's OPC UA server: **no simulated PLC is written here**,
  since one would test the engine against our own reading of the PLC.
- **A station is validated once.** The contracts mirror the file as written
  and stay permissive, so the studio can hold an incomplete draft; the engine
  only ever sees a station that cannot be invalid.
- **A piece is a project.** A controller, a protocol, a bridge between the
  two, a database provider, a device probe or a probe's bridge to a
  controller is a project named by its place (`DataRelay.Controllers.X`,
  `DataRelay.Protocols.X`, `DataRelay.Protocols.X.Y`,
  `DataRelay.Databases.X`, `DataRelay.Probes.X`, `DataRelay.Probes.X.Y`),
  a line in `EngineSetup` and a reference in its project; nothing else
  names it but a bridge, which names its controller and its protocol or
  probe.
- **Modules keep their borders**, and `DataRelay.Architecture.Tests` holds
  them: a new dependency between projects or modules is a design change,
  not a fix. Between the engine's parts and the studio's modules it is a
  line of the map in `ModuleMapTests`, with its reason, and the map has no
  cycle.
- **No backward compatibility** with earlier formats is kept.

## Code conventions

- Analyzer warnings are errors. The ones that surprise: unused usings
  (IDE0005), unused private members, fields never read, values never read
  and unused parameters (IDE0051, IDE0052, IDE0059, IDE0060; a parameter a
  delegate requires but does not use is named `_`), forbidden names (CA1711
  `…Permission`, CA1720, CA1716 also forbids Visual Basic keywords),
  constant arrays as arguments (CA1861), Unix-only APIs without a guard
  (CA1416). APIs banned in `src/` (RS0030) are listed with their reasons in
  `src/BannedSymbols.txt`. In `.editorconfig` the pattern `**/*.cs` misses
  files at a project's root; use `**.cs`.
- `System.Net` and `Microsoft.AspNetCore.HttpOverrides` both have an
  `IPNetwork`: write `System.Net.IPNetwork`.
- Comments are in English, short, and explain why. They never point at the
  project's history (who decided, when, in which change, an audit number):
  state the reason (`scripts/comment-guards.mjs` checks it). Use the
  clearest sentence, or a short list when the content is a list.
- One type per file, and each type cohesive. There is no line limit; a class
  that needs many `partial` files is a class to split.
- A `record` compares lists by reference: where equality by content
  matters, write `Equals`.
- **What makes a change better.** A change that neither fixes a defect nor
  adds a feature goes in only when one sentence justifies it by one of
  these, in this order when two disagree:
  1. *Correct*: an error made explicit instead of swallowed.
  2. *Held by the types*: a state that cannot happen made impossible to
     write (a null that cannot occur taken out of the type, an enum in
     place of strings or of flags that go in pairs); validation in one
     place, after which the code trusts.
  3. *One thing fewer*: a rule, logic or constant that existed twice; a
     dependency between types or modules; an abstraction with no second
     real use; a public member that can be internal or private; shared
     state (a lock, a mutable field, a timer) at equal guarantees;
     hand-written code that .NET or a library already offers with the same
     guarantees. A boundary held by a test in `DataRelay.Architecture.Tests`
     counts here too.
  4. *Clearer*: each type does one thing; a method stays at one level, it
     decides or it acts, never mixing the checks with the action; a word of
     the glossary in place of a synonym; a comment that says why in place of
     one that repeats the code.
  5. *Shorter*, at equal clarity.
  6. *Lighter*: an efficiency error removed anywhere (quadratic work on a
     list that grows, I/O in a loop, async code blocked on, a resource left
     open); anything else only measured, and only on the hot path (a run).

  Not enough: "it reads better to me", a cohesive class split only because
  it is long, a name changed outside the glossary, code moved without a
  concept fewer.

## Tests

- Every test carries a comment right above it, in English, with the whole
  rule (not the example) and the risk it avoids, and never sends the reader
  to another test for it. Before changing or removing a test, read that comment and say whether the
  change respects it.
- A failing test is right until the rule is deliberately changed. Changing a
  rule means changing the code, the test and its comment together, and saying
  so in the commit message.
- A failing test is repaired in test code (a fake, a fixture, a wait) only by
  saying so in full, and checking that the real behaviour stays covered by a
  test on the real code.
- A test that proves a defence is also tried the other way round: remove the
  defence, watch the test fail, put it back.
- No test is switched off: skipping is allowed only where the check cannot
  apply (`Assert.SkipWhen`, `test.skipIf`). `scripts/test-guards.mjs`
  checks this and the comment above every test.

## What keeps a change out

- `scripts/check.sh` runs in CI on every push and pull request, on Linux and
  on Windows: analyzer warnings as errors (unused code included), the banned
  APIs, knip, the guards, no known vulnerability. CI alone also builds the
  container image and starts it. A check is never loosened to let a change
  through.
- Every warning switched off in the code names one rule and its reason
  (`scripts/suppression-guards.mjs`).
- Each change is a commit of its own, whose message says why. The
  maintainer's go straight to `main`, and through a pull request only when
  the maintainer asks for one; anyone else's come through a pull request
  whose checks are green, approved by the maintainer (`.github/CODEOWNERS`).
  Whoever wrote the change, a person or an AI, reads its whole diff before
  it reaches `main`.

## Traps already met

- The build's binary has no `wwwroot` beside it: the page shows with
  `ASPNETCORE_ENVIRONMENT=Development` or from the published binary
  (`dotnet publish`, which builds the page before the .NET build).
- On Linux, `pkill -f`/`pgrep -f` with a pattern that appears in their own
  command line kill the shell (exit 144): use `"[D]ataRelay.dll"` and one
  command per call.
- On Linux, Firefox from snap cannot write to `/tmp`.
