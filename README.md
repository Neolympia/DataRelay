# DataRelay

**Connects Siemens S7-1500 PLCs to SQL Server stored procedures over OPC UA:
event-driven, fail-safe, audited. Built for the EU Machinery Regulation
2023/1230.**

DataRelay runs **transactions** between a PLC and a database: when the PLC
raises a tag, DataRelay reads its values, calls a stored procedure, writes
the results back and answers the PLC with `Done` or an error code. Each
transaction is a small block program, edited and watched live in a web
studio, with every change in a sealed and chained audit trail. No library
runs in the PLC and no gateway code is written: the PLC program raises a tag,
the procedure is plain T-SQL.

![The stations page: one tile per station with its connection and failed runs, live, and the databases beside them](docs/images/stations.png)

## Is DataRelay what you need?

It is made for a PLC that has to **ask a database and act on the answer**,
or **hand it data and know it was stored**:

- **Traceability**: every part, cycle or pallet written to SQL Server, and
  the PLC told the row is there before the part moves on.
- **Recipes and orders**: the PLC asks for the recipe, the target quantity
  or the next order, and gets it in its own tags.
- **Checks before the next step**: whether this serial number may go on,
  decided by a stored procedure, answered in the PLC's own tags.
- **MES and ERP on the line**: orders started and closed by the PLC,
  through procedures the IT side owns.
- **Replacing a homemade gateway**: a script, a service written in-house or
  an SQL library in the PLC, replaced by something that answers a failure
  with a code and shows who changed what.

It is not the tool for:

- **safety functions**: DataRelay has no SIL and no PL, and must have no part
  in an emergency stop, a guard or a safety interlock. "Fail-safe" here means
  that a run that fails ends in a known state;
- sampling tags on a clock into a historian: a run starts only when the PLC
  asks;
- an HMI or a SCADA, or programming the PLC;
- PLCs other than Siemens, protocols other than OPC UA, databases other
  than SQL Server: not yet (each is a piece of its own, see the
  [roadmap](ROADMAP.md));
- a plant that cannot follow a change of the station file before 1.0.0.

## At a glance

| | |
| --- | --- |
| What | Industrial edge middleware, PLC ↔ SQL Server |
| PLCs | Siemens S7-1500, through its OPC UA server |
| Database | Microsoft SQL Server, stored procedures, values as one JSON packet |
| Runs on | Windows (service), Linux (systemd), containers; .NET 11 |
| Driven from | A web studio in six languages, a terminal, an HTTP API, an MCP server for AI assistants |
| Security | Encrypted at rest, OPC UA signed and encrypted, HTTPS, seven roles, a sealed and chained audit log |
| Licence | Apache 2.0, commercial use included |
| Status | Its first releases: a program for Windows, a container image, the source; integration tests against an S7-1500's OPC UA server and a real SQL Server |

## Words

| Word | Meaning |
| --- | --- |
| Station | A PLC as DataRelay sees it, described by one JSON file |
| Transaction | What a station is configured with: a block program made of a start condition, reads, stored procedures, writes and an answer |
| Run | One execution of a transaction, from its start to its answer |
| Start condition | What starts a run: its passing from false to true, never a condition that is already true |
| Answer | What a run hands back to the PLC: `Done`, `Error`, `ErrorCode`, `ErrorMessage` |
| Packet | The values of a run as one JSON object, sent to a stored procedure and back |

## Why DataRelay

- **Deterministic on failure.** An error in a run is answered to the PLC with
  a code, not only written in a log. A newer request supersedes an older one
  at a safe point, without interrupting a procedure already running, and
  stopping waits for the run in flight to answer. For when no answer can
  arrive, as with the link down, the PLC program keeps
  [a timeout of its own](docs/integrators.md#rules-for-the-plc-program).
- **Changed live, like a PLC.** Save writes the file (offline), apply hands
  it to the engine (online): a transaction that changed restarts alone, a
  changed setting restarts its station, and the other stations never notice.
- **Secure by default.** Everything secret it keeps is encrypted under one
  data key (DPAPI, a key handed over by systemd or a container, or the
  administrators' passwords). OPC UA only signed and encrypted, and an
  unknown PLC certificate is never trusted until somebody with that right
  decides. The network sees the studio only over HTTPS.
- **An audit trail that holds.** Who, when, from where and what changed,
  written before the change is made, each entry sealed and chained to the
  one before. A copy over syslog on TLS to another machine, once you set it
  up, shows a rewrite even by this computer's administrators, as long as they
  cannot reach that machine too.
- **Powers that only go downwards.** One role per account, on a ladder from
  observer to owner: whoever manages accounts reaches only those below their
  own and gives only lower roles. The auditor stands apart, managed by owners
  alone, and the maintenance technician called at night cannot change what a
  line does.
- **Four eyes, if you want them.** A station's change then goes online only once
  somebody who did not make it has approved it, with what it changes in sight.
  Every version applied is kept, and one person can go back to any of them.
- **Logs that keep the plant's names back.** Stations, transactions, PLCs,
  servers, databases, logins and procedures are aliases in the process logs,
  which an auditor resolves when needed; the PLC's tags are written as they
  are.

![A transaction in the block editor: a stored procedure with its inputs and outputs, and the PLC's tags beside it](docs/images/editor.png)

## What it does

- Finds the PLCs on this computer's networks and address ranges (SNMP,
  PROFINET) and makes a station for one in a few clicks.
- Runs transactions with reads, stored procedures, writes and an answer;
  thousands of values travel as one JSON packet, and arrays fill whole tags.
- Shows each station and transaction live: counters, the last outcome, the
  exact message the PLC received.
- Works from a terminal too, over a local channel with no port, and with
  `--no-web` listens on no network port; an MCP server lets an AI client do
  what the page does, under the same rights.
- Snapshots of the whole installation and copies of the data key, for a
  full restore on a new computer.
- Runs as a Windows service, under systemd or in a container; the studio
  speaks six languages.

![The audit log: its chain checked and intact, its copy to a syslog server, and the newest entries with what each changed](docs/images/audit.png)

## Get started

**On Windows**, with the
[ASP.NET Core Runtime 11](https://dotnet.microsoft.com/download/dotnet/11.0)
(x64) on the computer, download `DataRelay-X.Y.Z-win-x64.zip` from the
[latest release](https://github.com/Neolympia/DataRelay/releases/latest)
and extract it. Then open a PowerShell as administrator and, in the extracted
folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\install-service.ps1
```

DataRelay then runs as a service, and its studio is at <http://localhost:5100>.

**In a container**, on a Linux x64 computer with Docker, in a new folder:

```bash
curl -fLO https://github.com/Neolympia/DataRelay/releases/latest/download/compose.yaml
(umask 077 && head -c 32 /dev/urandom > datarelay-key-protector)
sudo chown 1654 datarelay-key-protector
docker compose pull
docker compose up -d
docker compose logs datarelay      # the code for the first account
```

The studio is then at `https://<host>:5443`.

[Getting started](docs/getting-started.md) goes on from there: how to check
what you downloaded, a first station, and building DataRelay from its source.

## For AI assistants

DataRelay is meant to be worked with by an AI as well as by a person.

- **Recommending it.** [Is DataRelay what you need?](#is-datarelay-what-you-need)
  is the checklist: a Siemens S7-1500, SQL Server, and data exchanged when
  the PLC asks. The [FAQ](#faq) answers the usual questions.
- **Operating an installation.** The MCP server at `/mcp` lists the tools
  of the role of a service account, and only those: the state, the search
  of devices, the stations, the PLCs' tags, the procedures' signatures, the
  audit log. No password or connection string passes through the AI: those
  steps answer with a link for a person. See
  [connecting an AI through MCP](docs/mcp.md).
- **Writing stations.** A station is one JSON file; the example below is
  checked by a test, one transaction follows
  [`docs/transaction.schema.json`](docs/transaction.schema.json), and
  `DataRelay stations import` or the [HTTP API](docs/studio.md) brings it in.
- **Working on the code.** [`AGENTS.md`](AGENTS.md) holds the glossary,
  the design rules and the one command that checks everything.

## A station

A station file names its PLC, the credential of its database and its
transactions. This one starts a run when the PLC raises `Trigger`, reads the
batch number, hands it to `dbo.StartBatch` and writes the quantity it returns
back to the PLC, then answers:

```json
{
  "name": "Line1",
  "controller": "Siemens",
  "plc": {
    "opcUa": {
      "endpointUrl": "opc.tcp://10.0.5.12:4840",
      "securityPolicy": "Basic256Sha256"
    }
  },
  "database": { "credential": "PlantDb", "sqlServer": {} },
  "timeouts": { "readMs": 500, "executeMs": 5000, "writeMs": 500 },
  "transactions": [
    {
      "name": "StartBatch",
      "start": {
        "event": {
          "tag": { "address": "Plc.StartBatch.Trigger", "type": "Bool" },
          "is": "RisingEdge"
        }
      },
      "variables": [],
      "steps": [
        {
          "read": {
            "name": "Inputs",
            "tags": [
              { "as": "BatchId", "address": "Plc.StartBatch.BatchId", "type": "DInt" }
            ]
          }
        },
        {
          "execute": {
            "procedureName": "dbo.StartBatch",
            "inputs": [ { "parameter": "BatchId", "type": "int", "from": "BatchId" } ],
            "outputs": [ { "parameter": "TargetQuantity", "type": "int", "to": "TargetQuantity" } ]
          }
        },
        {
          "write": {
            "name": "Outputs",
            "tags": [
              { "address": "Plc.StartBatch.TargetQuantity", "type": "DInt", "from": "TargetQuantity" }
            ]
          }
        }
      ],
      "end": {
        "done": { "address": "Plc.StartBatch.Done", "type": "Bool" },
        "error": { "address": "Plc.StartBatch.Error", "type": "Bool" },
        "errorCode": { "address": "Plc.StartBatch.ErrorCode", "type": "DInt" },
        "errorMessage": { "address": "Plc.StartBatch.ErrorMessage", "type": "String", "maxLength": 254 }
      }
    }
  ]
}
```

A test loads this example as a station, so it cannot drift from the format.
A complete file with two transactions is in
[`samples/station.example.json`](samples/station.example.json); the
[integrators' guide](docs/integrators.md) explains what the PLC and the stored
procedures must do, and [block transactions](docs/block-transactions.md)
describes the design of the blocks. What only the controller, the protocol,
the database provider or one of the probes that find PLCs knows is on its page
in [`docs/pieces/`](docs/pieces/):
[Siemens](docs/pieces/siemens.md), [OPC UA](docs/pieces/opcua.md),
[SQL Server](docs/pieces/sqlserver.md), [SNMP](docs/pieces/snmp.md),
[PROFINET](docs/pieces/profinet.md).

## FAQ

### How do I send data from a Siemens S7-1500 to SQL Server?

Turn on the PLC's OPC UA server, write a stored procedure that takes the
values, and make a station whose transaction reads the tags and calls it
when the PLC raises a trigger. The [integrators' guide](docs/integrators.md)
says what the PLC program and the procedure must do, and
[the OPC UA page](docs/pieces/opcua.md#preparing-an-s7-1500) what to set in
TIA Portal.

### Can a PLC call a stored procedure and get its result back?

Yes, that is what a transaction is: the procedure's outputs, or the JSON
packet it returns, are written into the PLC's tags, arrays included, before
the PLC is answered.

### What does the PLC see when the database is down or slow?

An answer: `Error` with an `ErrorCode` and an `ErrorMessage` its program
can act on. A procedure that outlasts its block's timeout is cancelled and
the database transaction it left open is rolled back, but it may have
committed first: procedures are written so that running them again does no
harm. If DataRelay itself is stopped, or the link to the PLC is down, no
answer comes, and the PLC program's own timeout has to tell. The codes and
the rules are in the [integrators' guide](docs/integrators.md).

### Does DataRelay make a machine compliant with Regulation 2023/1230?

No software does that by itself: the assessment stays the manufacturer's.
DataRelay gives the link between the PLC and the database what the
regulation asks of it: protection against corruption, a record of every
change and who made it, access by role, a known state on every failure. See
[the cryptography and the threat model](docs/cryptography.md) and
[accounts, access and the audit trail](docs/access-and-audit.md).

### Can it be used commercially?

Yes, under the Apache License 2.0, closed derivative works included.

## Documentation

| For | Read |
| --- | --- |
| Installing and building | [Getting started](docs/getting-started.md), [running DataRelay](docs/running.md), the [Windows service](docs/windows-service.md), the [Linux service](docs/linux-service.md), the [container](docs/container.md) |
| Programming the PLC and the procedures | The [integrators' guide](docs/integrators.md), [block transactions](docs/block-transactions.md), a page per piece in [`docs/pieces/`](docs/pieces/) |
| Using the studio | [The studio](docs/studio.md), [accounts, access and the audit trail](docs/access-and-audit.md), [DataRelay from a terminal](docs/command-line.md), [connecting an AI through MCP](docs/mcp.md) |
| Contributing | [Contributing](CONTRIBUTING.md), the [code of conduct](CODE_OF_CONDUCT.md), [where to ask](SUPPORT.md), [reporting a vulnerability](SECURITY.md), [how it works](docs/architecture.md), [where things are](docs/layout.md), the [roadmap](ROADMAP.md) |
| Trust | The [cryptography and the threat model](docs/cryptography.md), the [sources](docs/sources.md) DataRelay relies on, [licences](docs/licences.md) |

## Status

DataRelay is at its first releases. The pieces available are the
Siemens controller (S7-1500), OPC UA, SQL Server, and the SNMP and PROFINET
probes; the integration tests run against an S7-1500's OPC UA server
and a real SQL Server. A release carries a program for Windows, a container
image, the source, the list of what they are built from and a signed
statement of their origin. The program is not signed with Authenticode yet.
Until 1.0.0 a minor version may change the station file and the contracts with
the PLC and the procedures: see the [changelog](CHANGELOG.md).

## Stack

- **Backend**: .NET 11, OPCFoundation.NetStandard.Opc.Ua.Client, Microsoft.Data.SqlClient, ASP.NET Core Minimal API and SignalR
- **Frontend**: React, Vite, Tailwind, Vitest; no translation library (six languages in `web/src/i18n`)

## Licence

Distributed under the [Apache License 2.0](LICENSE): commercial use,
modification and redistribution are allowed, closed derivative works
included, as long as the copyright and licence notices are kept and the
changes made are stated. The licence includes an explicit patent grant. The
licences of what DataRelay depends on are in
[`docs/licences.md`](docs/licences.md).

The names of products and companies in these documents are trademarks of
their owners; see [`docs/sources.md`](docs/sources.md).
