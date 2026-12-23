# The studio

The page DataRelay serves, and the API under it.

## The stations page

The stations page shows one tile per station: name, PLC address, connection
state (or "not applied", when only the file exists; "credential unusable"
when its credential could no longer serve it as it started, and then it asks
nothing of its PLC until it is applied again), number of transactions
and errors, and a warning when there are changes saved but not applied or
problems in the file. One click, a tap or Enter opens a station, and it can
open in a new tab as any link; inside, the
transactions are the rows of a table, each opened with one click, with its
counters, the outcome of its last run and the exact error message that
reached the PLC. At the
end there is always the dashed tile **Add station**, for whoever may change
the configuration. It searches this computer's networks, and the ranges of
addresses given, for PLCs, over [SNMP](pieces/snmp.md) and
[PROFINET](pieces/profinet.md); choosing one that is ready, or
entering it by hand, leads to the station's name, the controller (only
Siemens is available so far) and the PLC's address (`10.0.5.12` becomes
`opc.tcp://10.0.5.12:4840`), and creates a draft to complete inside the
station. The page's address follows the navigation
(`#/stations/linea1`, `#/stations/linea1/Load`), so Back and reload work.

Beside the stations, or under them on a narrower screen, whoever may set
credentials has the column **Databases**: each database by the name stations
give it, with its server, who uses it and whether it answers. **Add database**
takes the server, the database and a user with its password, or the account
DataRelay runs as, or a whole connection string; **Test connection** tries it
before it is saved. The password never comes back to the page, so it is typed
again at every change. While the page is open and in sight, each database is
asked every 30 seconds, with a new connection that runs nothing, and the
answer is shared by every open page; with nobody looking, none is asked. What
does not answer says why: the server out of reach, its certificate not
trusted, the login refused, or the database missing or closed to the login. A
refused login is not tried again by itself, since repeated attempts can lock
it: only **Check now** or a new value does. These requests do not lengthen the
person's session. A station's settings choose the database from the same list.

While a page of the stations is open, a screen reader is told what changes:
a station connected to its PLC or no longer, a transaction whose runs start
failing or succeed again, DataRelay not answering or answering again. A
single run is not told: the first change is told at once, and those that
follow within five seconds together, the first three by name and the others
counted.

## The live state

The state travels two ways: `GET /api/state` for the first state snapshot, and a
SignalR channel on `/hub/live` that pushes a new one only when something has
really changed, at most twice a second. A plant at rest makes no traffic, a
frantic one still makes two messages a second.

## Changing stations while running

Stations can be changed while running, as in TIA Portal: **saving** writes
only the file (offline), **applying** sends it to the engine (online), which
replaces that station without touching the others. The two versions can be
compared before applying. Applying touches only what changed: when one
transaction in a hundred is edited, only that one restarts, on the same
session with the PLC, and the other ninety-nine do not notice; only a change
of the station's settings (endpoint, security, credential, parallel
executions) restarts the whole station. A change of its write timeout, which
every answer uses, restarts all its transactions. Whatever stops always finishes its
run first and answers the PLC.

A restart runs what ran before it: DataRelay starts the stations that were
online, each with the version last applied. A change saved but not applied
stays a change to apply, a station taken offline stays offline, and one whose
file was deleted runs until it is taken offline. A station online that cannot
start, because its credential is missing for instance, is left out and
reported in the log, and is tried again at each start until it is applied
again or deleted. At most 256 stations are online at once.

Each time a station is applied, the exact text applied is kept as a
**version**, numbered from 1, with who applied it, when and why. Going back to
a version applies its text again, with a reason and the checks of any other
change, and makes a new version that says which one it came from. The saved
file is left as it is, so a change somebody is half way through is not lost,
and shows as a change to apply. Versions are never changed nor deleted: a
deleted station keeps its own, and a new station that takes its file name goes
on from their number. On the page they are under **Versions**, beside the
station's settings: opening one shows where it differs from what runs or from
the saved file, and whoever may apply goes back to it from there. They are also
reached from the terminal
([`stations versions`](command-line.md#going-back-to-a-version)), the API and
MCP; a deleted station that does not run has no page any more, so its versions
only from these.

When two people have the same station open, the second to save is refused and
told that the station has changed meanwhile: nothing of the first one's work
is lost. The station API:

| Method and path | What it does |
| --- | --- |
| `GET /api/stations` | every file with its errors, whether it runs and whether it differs from what runs |
| `GET /api/stations/{id}` | the file, its stamp, its errors and the text of the online version |
| `GET /api/stations/{id}/compare` | the online/offline differences, field by field |
| `GET /api/stations/{id}/signature?procedure=…` | a stored procedure's parameters (name, type, `OUTPUT`, whether DataRelay can pass the type), read with the credential of the saved file; needs the right to edit, and waits at most 5 s for SQL Server |
| `POST /api/stations` | creates a draft from `{"name", "endpoint", "controller"}`; the server chooses the file name and returns it in `id` |
| `PUT /api/stations/{id}` | saves offline; a draft with errors is kept, and the errors come back with the file's new stamp. With `?stamp=…`, the stamp of the file the change was made from, a file somebody has changed or deleted since is left as it is and the save refused (409, `config.edit.changedMeanwhile`); without it, whatever is there is replaced |
| `POST /api/stations/{id}/delete` | deletes the file; the station running from it stays online; body `{"reason": "…"}` required |
| `POST /api/stations/{id}/apply` | applies: only a file without errors and with its credential present; body `{"reason": "…"}` required; the answer gives the number of the `version` it made |
| `GET /api/stations/{id}/versions` | the versions, the newest first: number, who, when, why, the version it came from (`origin`, null when the file will not open) and whether it is the one that runs |
| `GET /api/stations/{id}/versions/{number}` | one version, with its text |
| `GET /api/stations/{id}/versions/{number}/compare` | where it differs from what runs (`online`) and from the saved file (`offline`), field by field; null for a side there is not |
| `POST /api/stations/{id}/versions/{number}/apply` | goes back to it: the station runs from its text, as a new version; body `{"reason": "…"}` required |
| `POST /api/online/{name}/take-offline` | stops a station and removes it from the engine; body `{"reason": "…"}` required |
| `POST /api/online/{name}/retry` | a running station waiting to reach its PLC tries again now instead of at the end of its wait (up to 30 s); needs the right to operate the stations, no body, and is not in the audit trail, since only the moment of the attempt changes |

The databases' API needs the right to manage credentials:

| Method and path | What it does |
| --- | --- |
| `GET /api/credentials` | the credentials with the server, database and login of each, never the password, the stations naming them, and the providers |
| `PUT /api/credentials/{name}` | sets one, from `{"provider", "value"}` with a whole connection string, or `{"provider", "server", "database", "login", "password", "trustCertificate"}` |
| `DELETE /api/credentials/{name}` | removes one |
| `GET /api/credentials/standings` | whether each one's database answers: `Online`, `Unreachable`, `CertificateRefused`, `LoginRefused` or `DatabaseRefused`, with the driver's message; an answer is shared for 20 s |
| `POST /api/credentials/{name}/check` | asks one now, waiting at most 5 s |
| `POST /api/credentials/check` | tries a connection without keeping it; the body is that of `PUT` |

Accounts are managed from `/api/users` (by administrators and owners, each
[within their reach](access-and-audit.md#roles-and-permissions)), one's own
password from `POST /api/access/password`; an external system calls the API with
a key, `Authorization: Bearer drk_…`. With the same kind of key an AI's client
calls the MCP server at `/mcp`: see [docs/mcp.md](mcp.md).

`{id}` is the file name without `.sealed`. Every request to `/api` needs the
`X-DataRelay` header or a key (`Authorization: Bearer drk_…`), which a
foreign page open in the same browser cannot add: reads too, since some of
them open a session on a PLC or reach the database. The one exception is a
controller's script for the page, which the page loads with `import()`. Every
change goes into the audit trail before it is made; if the audit trail cannot
be written the change is refused with `503` and the code
`audit.unavailable`.
