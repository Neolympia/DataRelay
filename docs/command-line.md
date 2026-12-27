# DataRelay from a terminal

Everything a person does on the studio's page can also be done from a
terminal on the computer DataRelay runs on, without a browser. Each command
is a client of the running DataRelay: it does its work through the same
route the page uses, so it is allowed what the account's role allows, it is
refused with the page's own reasons, and what it changes goes into the audit
log like any change made on the page. Nothing works on the data folder
behind DataRelay's back, so a command serves a Windows service, a systemd
service, a container and `--no-web` alike.

`DataRelay --help` lists the commands, and `DataRelay <command> --help` says
what each one takes. `DataRelay --version` prints the version and, after a
plus, the commit it was built from, which a build outside the repository's
clone (the container image's) does not know; every start says the same in
its log.

## Reaching DataRelay

A command finds DataRelay on its **local channel**: a named pipe on Windows,
and the socket `channel/datarelay.sock` in the data folder on Linux. The
channel is found from the data folder (on Windows the file
`channel\datarelay.pipe` names the pipe, whose name is new at each start), so
a command has to be run with the same `DATARELAY_DATA` as the DataRelay it is
meant for; two installations on the same computer never answer for each other. The channel is open in
every phase of the start, `--no-web` included, and only to the account
DataRelay runs as and the system's administrators (`root` on Linux;
`Administrators` and `SYSTEM` on Windows).

| Where DataRelay runs | How a command is run |
| --- | --- |
| By hand, in a terminal | In a second terminal of the same account, with the same `DATARELAY_DATA` |
| Windows service | In a terminal opened as administrator, with `DATARELAY_DATA` set to the service's data folder ([windows-service.md](windows-service.md)) |
| systemd service | With `sudo env DATARELAY_DATA=/var/lib/datarelay /opt/datarelay/DataRelay <command>`, never as the service's account ([linux-service.md](linux-service.md)) |
| Container | `docker compose exec datarelay /app/DataRelay <command>`, or a second container of the same service with `docker compose run --rm datarelay <command>`, which reaches the socket on the shared data volume ([container.md](container.md)) |

No DataRelay answering on the channel, or on Windows a pipe that does not
belong to DataRelay's account, ends the command with exit code 4 before
anything is asked.

## Signing in

The channel does not replace an account: every command but the few below
signs in with a DataRelay account, as on the page.

- `--account <name>` names it; without it, the name is asked. The password
  is always asked, without echo.
- `--key-file <file>` signs in with a service account's API key instead,
  read from a file only its owner can read; a file other accounts can read
  is refused. The commands that take a person do not have it: those that
  export the key copy, turn the key passwords on or off, change one's own
  password, add a person's account or set somebody's password.
- When the input is piped, each answer is one line of it, in the order the
  questions come.

No secret is ever taken from the arguments, which every account on the
computer can read, nor kept on the disk between commands: each command
opens its own session and closes it when done.

A few commands work where nobody can sign in. `DataRelay setup` makes the
first account, `DataRelay unlock` unlocks a data key kept under the
administrators' passwords, and `DataRelay key-copy restore` and
`DataRelay start-over` serve a data key that will not open. They need no
code from the data folder: whoever can open the channel can read that folder
already. `DataRelay accounts recover` signs in with no account either, since
it is for an owner nobody can sign in as any more
([a forgotten password](access-and-audit.md#a-forgotten-password)). The audit
log records them as done from a terminal on the local channel, with the
system's account at its other end.

## What a command writes

What a command answers goes to the standard output; its questions, its
messages and its failures go to the error stream, so a script can read the
answer alone. With `--json` a command writes the route's answer as DataRelay
sent it. A password chosen for a new account, a snapshot or a key copy is
asked twice. A file a command writes is new, and only its maker, the
administrators and the system can read it.

## The commands

| Command | What it does |
| --- | --- |
| `setup` | Makes the first account; `setup restore` brings an installation back from its snapshot and key copy instead |
| `unlock` | Unlocks the data key with an administrator's password after a restart |
| `state` | Shows the stations, their connection and their transactions' runs; `--watch` keeps showing them |
| `configuration` | Shows the stations' folder and the station files left out at the start |
| `accounts` | Lists the accounts, adds a person or a service, sets an account's role and permissions (`accounts access`, with `--role` and a `--grant` for each permission) or its password, removes one, within [who manages whom](access-and-audit.md#roles-and-permissions); `accounts recover` sets the password of an owner nobody can sign in as |
| `keys` | Makes a service account's API key, shown or written once, or revokes one |
| `password` | Changes one's own password |
| `key-passwords` | Turns the key passwords on or off |
| `four-eyes` | Says whether a station's saved file needs a second person's approval, and how many people can give it; turns that on or off |
| `stations` | Lists, shows, compares, imports, approves, applies, deletes or takes offline a station; lists its versions and goes back to one; saves a new one as a draft; has one waiting for its PLC try again now; reads a procedure's signature; searches for devices to make one for |
| `credentials` | Lists the databases' credentials, says whether their databases answer, checks one now, sets one, asked without echo, or removes one |
| `certificates` | Lists the PLCs' certificates and DataRelay's own; trusts, distrusts or discards a PLC's |
| `plcs` | Lists the PLCs, browses one's tags, finds a text's declared length |
| `snapshot` | Says when the last snapshot was made and what waits for the next start; writes a snapshot into a new file, puts one aside for the next start, or cancels it |
| `key-copy` | Says when the last key copy was made and whether a new one is due; writes a key copy into a new file, or puts the data key back from one |
| `start-over` | Sets aside what a data key that will not open kept, and starts as a new installation |
| `audit` | Lists the audit log's entries, filtered as on the page, or verifies the whole log |
| `audit-copy` | Shows, sets or stops the audit log's copy to a syslog server |
| `aliases` | Writes process log lines out with each alias's value beside it |

### Searching for devices

`DataRelay stations search` searches this computer's networks for devices a
station can be made for, waits for the search to end and writes where it
looked and each device found, with its state. `--range 10.0.7.1-10.0.7.254`
adds addresses beyond those networks, at most 1024 in each range and 8
ranges; `--ask` names what a probe asks for a search, as `probe.field`, such
as a password of reading, asked without echo and not kept. The search only
reads, at a low pace, and takes ten minutes at most. A single one runs at a
time, for everybody: a command asked meanwhile shows that one, and says so
on the error stream. Ctrl+C stops the search the command began. The exit
code is 1 when the search did not go through everything.

`stations search show` writes the search running or the last one's results, kept
five minutes; `stations search stop` stops it. They need the integrator's role
or a higher one, and the audit log records each search begun, with the networks
and ranges it goes through.

### Applying a station

`DataRelay stations compare <id>` shows what the saved file would change of what
runs, and its stamp; `DataRelay stations apply <id> --stamp <stamp> --reason "…"`
puts that text online and no other. A file saved again meanwhile is refused:
compare it again and look at what it would change now. It needs the
integrator's role or a higher one.

### Going back to a version

`DataRelay stations versions list <id>` writes a station's versions, the newest
first, each with when it was applied, by whom and why; the one that runs is
marked `online`. `stations versions compare <id> <number>` says where one
differs from what runs and from the saved file, and `stations versions show`
writes its text. `DataRelay stations versions apply <id> <number> --reason "…"`
goes back to it: the station runs from that text, as a new version, and its
saved file stays as it is. That needs the integrator's role or a higher one;
the others need only the observer's.

### Four eyes

`DataRelay four-eyes show` says whether [four eyes](studio.md#four-eyes) are on
and how many people can approve; `four-eyes on` and `four-eyes off` take an
owner. With them on, `stations list` marks each station that waits for an
approval. `stations compare <id>` shows what the saved file would change and its
stamp, and `stations approve <id> --stamp <stamp>` approves that text and no
other: it takes a person allowed to approve who has not saved the file since the
station was last applied, signed in with their own account.

### The audit log

`DataRelay audit list` writes the newest entries first, each with its
number, time, action, who acted, how and from where, and what changed. It
takes the page's filters: `--from` and `--to` (a date, or a date and time
with its offset), `--actor`, `--action` (as `StationSaved`), `--target`, and
`--limit`. When more entries are older, the error stream says which
`--before` reads the next page. An entry whose text is no longer the one
written is marked `NOT INTACT`.

`DataRelay audit verify` walks the whole log and exits with 8 when an entry
is unreadable, altered or out of the chain, naming the file and the line,
so a check run on a schedule reads its exit code alone. Both need the
auditor's, an administrator's or an owner's role.

`DataRelay audit-copy set <host>` copies the log to a syslog server over TLS, at
port 6514 unless `--port` says otherwise, trusting the computer's authorities,
or with `--trust <file.pem>` the certificates of that file alone; setting or
stopping the copy needs an owner.

### Log aliases

Once the data key opens, the process logs name no part of the plant: each value
appears as an alias such as `alias-3f9a2c1e`. `DataRelay aliases <file>` writes
the file's lines out with each value beside its alias, told back by the running
DataRelay with its own dictionary; without a file it reads the lines from its
input, after the answers to its sign-in when those are piped too. Every time an
alias is resolved, the audit log records which ones, never their values. It
needs the auditor's, an administrator's or an owner's role, or the permission to
translate logs. Client addresses are remembered up to 10 000: past them a new
address is still hidden, but its alias can no longer be resolved. A value over
1,024 characters is hidden in its field and never remembered; one over 128 is
written beside its alias once in a text, at the first place.

```bash
sudo journalctl -u datarelay -n 200 --no-pager > datarelay.log
sudo env DATARELAY_DATA=/var/lib/datarelay /opt/datarelay/DataRelay aliases datarelay.log --account auditor
```

## Exit codes

A code keeps its meaning once given, for scripts and service managers
alike.

| Code | Name | Meaning |
| --- | --- | --- |
| `0` | `Done` | Done. |
| `1` | `Fault` | A fault nothing foresaw, or one the system put in the way of what was done. |
| `2` | `Refused` | What was given was wrong: the command line, an answer, a key file, or a file to read or write. For DataRelay itself, the start was refused. |
| `3` | `StartAgain` | A restore at the first start is in place and wants the start that puts it to use. |
| `4` | `Unreachable` | No DataRelay answers on the local channel of the data folder, or the pipe that answers is not DataRelay's account's. |
| `5` | `NotSignedIn` | A wrong name, password or key, or too many wrong answers. |
| `6` | `Forbidden` | The account's role and permissions do not allow it. |
| `7` | `Declined` | DataRelay refused, and said why; or a station was imported under a name another station already uses. |
| `8` | `NotIntact` | The audit log was verified and is not intact. |
| `130` | `Interrupted` | Stopped with Ctrl+C before it was done. |
