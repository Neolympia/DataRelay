# How DataRelay works

[`layout.md`](layout.md) says where each part sits; this page says how the
parts work together, in the words of the glossary in
[`AGENTS.md`](../AGENTS.md). It names the types to read next, not every
type there is.

```text
 PLC ──(protocol: OPC UA)── engine ──(provider: SQL Server)── database
                              │
                     studio: routes, page, terminal commands, MCP
```

## The parts

- **Contracts** (`DataRelay.Contracts`): a station as it is written in its
  file. They are permissive on purpose, so the studio can hold a draft that
  is not finished yet.
- **The engine** (`DataRelay.Engine`): it reads stations, runs their
  transactions and keeps what is encrypted. It knows no PLC, no database and
  no studio.
- **The pieces**: one project each for a controller, a protocol, a bridge
  between the two, a database provider, a device probe or a probe's bridge.
  Only `DataRelay.Engine.Hosting` names them, in `EngineSetup`; the engine
  sees them through the interfaces in `Engine/Pieces` and finds them in the
  `PieceCatalog`.
- **The studio** (`DataRelay.WebStudio`): the installed program. It starts
  the engine and serves the page, the API, the dashboard's live channel, the
  terminal's commands and the MCP server, all on the same routes.

The borders between them are held by `DataRelay.Architecture.Tests`.

## A station, from its file to the engine

1. A station is one JSON document, kept in one file sealed with the data
   key (`StationFile`).
2. `StationParser` turns the contract into a `Station` that cannot be
   invalid, and reports every problem at once rather than the first one.
   Each transaction becomes a `TransactionProgram`: its condition well
   formed, every named value given a value above where it is used, every type
   matched, every literal already converted. Nothing after this checks
   again.
3. The pieces are picked from the catalog by name at this point, never at
   each run: from then on the station holds the pieces themselves.
4. A start reads what was applied, never what was only saved: `StationSet`
   opens the files of the `online/` folder. A broken one does not stop the
   others: the sound stations run and the errors of the rest are reported.

In the studio, `StationEditor` is the only place a station changes, as in a
PLC's engineering tool: **save** writes the file (offline), **apply** hands a
sound file to the engine (online) and keeps it as what the next start runs
(`OnlineFolder`) and as a new version of the station (`VersionFolder`): both on
the disk before the engine hears of it, so what runs is never something a
restart would lose or nobody could come back to. Going back to a version takes
the same way, with the same checks. With four eyes on, it hands over a saved
text only if it is approved or already ran: `DraftApprovals` holds that rule, on
who saved the text and who approved it (`DraftFolder`), whichever way the
request came. Every change is written to the audit log
before it is made, and is not made if it cannot be written.

## A station at work

`StationSupervisor` holds the stations the engine runs. Each one has a stop
signal of its own, so changing one never disturbs the others.

`StationRunner` keeps one station alive: connect, arm every transaction,
wait for the link to drop or a runner to fail, close, back off, connect
again. A station that cannot reach its PLC retries forever without holding
the others up. Connections across stations are staggered, and each station
limits how many procedures run at once, so a burst of starts cannot swamp
its database. A revised station keeps the runners of the transactions that
did not change, with their runs in flight.

## A run

`ProgramRunner` arms one transaction. Idle, it costs nothing: it watches the
tags its start condition names and wakes only when one of them changes.

1. **Start.** `ConditionWatch` starts a run the moment the whole condition
   turns from false to true. The values heard first only set the baseline:
   after a restart, a condition already true may be a request already
   served.
2. **Confirm.** On a condition of more than one tag, `StartConfirmation` reads
   the tags compared again, since a PLC may have sampled each at a different
   moment. A short first READ goes in the same request. Refused, the start writes
   nothing and supersedes nothing.
3. **Clear.** `ProgramAnswer` clears the last answer on the PLC.
4. **Blocks.** `ProgramSteps` goes through the blocks once, top to bottom:
   reads from the PLC, values set, stored procedures, writes to the PLC. The
   values travel to and from a procedure as a packet (`PacketJson`). Each
   block has its own timeout.
5. **Answer.** `ProgramAnswer` writes `Done`, or `Error` with `ErrorCode`
   and `ErrorMessage`. An error the run meets becomes an answer, not just a
   log line, so the operator sees it on the PLC.

Two rules decide what happens when things overlap or fail:

- **The newest request wins.** A start that comes while a run is in flight
  is a newer request, and only the newest gets an answer, since the answer
  carries no request id. The older run stops at the first safe point: a
  block not yet begun does not begin, a procedure already running finishes
  (only its own timeout cuts it off), and nothing more is written to the
  PLC. This is why stored procedures must be idempotent and
  transactional.
- **Stopping cancels nothing.** On a revision or a shutdown the runner stops
  listening and waits for the run in flight to answer. A start that comes in
  between is left to the PLC's timeout and retry. `EngineService` bounds the
  wait so that a service manager never kills the process mid-answer.

## What is kept, and the data key

What DataRelay keeps - stations and their versions, credentials, accounts and
sessions, the audit log, the dictionary of the log aliases - is sealed with one
data key (`DataSeal`, AES-GCM), each file tied to a purpose so it can be
neither changed nor made to read as another one. The data key itself is
protected by the system:

- on Windows, DPAPI for the account DataRelay runs as (`DpapiKeyKeeper`);
- on Linux, a key made at installation and handed over at each start by
  systemd or the container (`HandedOverKeyKeeper`);
- optionally, the administrators' passwords instead (`SlotKeeper`): after a
  restart nothing runs until one of them unlocks it.

Without a key that opens, nothing is read and nothing falls back on a plain
file. A key copy and a snapshot are the two halves of a full restore.

## The start

The start goes in phases, each of which a test can run without the program:

1. `KeyStart`: the data key opened, unlocked first if it is under the
   administrators' passwords (`LockedStart`); the logs put behind aliases.
   Under a key that will not open, only the page that puts a key copy back
   or starts over is served, until a restart.
2. `StudioStart`: a snapshot waiting to be restored put in place, the
   HTTPS certificate checked, the engine prepared (`EnginePreparation`: the
   seal, the protocols, the stations read), then the studio.
3. `StudioApp`: with the web, the page and API on their ports; with
   `--no-web`, the same routes on the local channel alone.

The local channel (`LocalChannel`: a named pipe on Windows, a Unix socket
on Linux) is open in every phase, to the account DataRelay runs as and the
system's administrators. The terminal's commands go through it and still
sign in with a DataRelay account.

## The studio

- **Access.** Code checks capabilities, never roles (`Capability`); a role
  is a named bundle of them, and a grant adds one to an account
  (`RoleCapabilities`). Who manages whom, and what may be given, is written
  once, in `RoleHierarchy`: the page, the terminal, the MCP tools and the
  restore of a snapshot all ask it, and the page shows what it answers
  instead of deciding again. See
  [roles and permissions](access-and-audit.md#roles-and-permissions).
- **One route, three ways in.** The page, the terminal's commands and the
  MCP server do the same work through the same routes under the same
  capability; two parity tests fail on a route with no terminal command and
  on one with no MCP tool, unless a reason is written for it.
- **The live state.** The engine keeps its state in `EngineState`, where
  writers bump a version number instead of raising events. `LiveBroadcaster`
  pushes it over SignalR only when something is new and at a bounded rate,
  so a busy plant costs one message per tick.
- **The audit log.** `AuditLog` is only ever added to: each line sealed
  and carrying the hash of the one before, so a line taken out shows when
  the chain is checked. Whoever can open the data key could still rewrite
  the chain from a point on; a copy kept off the machine, over syslog on TLS
  (`AuditCopier`), catches that.
- **The process logs.** Every value naming the plant is written as an alias
  (`LogAliases`), so the logs can be shared; whoever holds
  `TranslateLogs` can tell them back.
