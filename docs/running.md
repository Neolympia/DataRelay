# Running DataRelay

What DataRelay keeps and where, how it is reached, how it opens to the
network and how it stops. For a service, read this with the guide for
[Windows](windows-service.md), [Linux](linux-service.md) or a
[container](container.md).

## The program and what it keeps

`DataRelay [--no-web]` runs DataRelay; `DataRelay --help` lists the
terminal's commands, which reach the running DataRelay over its local channel
and do whatever the page does ([docs/command-line.md](command-line.md)):

- stations are kept in a folder, each encrypted in a `<id>.sealed` file (up to
  256, unique names), so nothing in it can be read or written without the
  program. It is `DATARELAY_CONFIG`, and failing that `stations/` in the data
  folder, wherever `DATARELAY_DATA` puts it; a folder that does not exist is
  created, because a freshly installed plant has nothing yet;
- its `online/` folder holds what was applied, one file for each station: the
  exact text it was applied with, until it is taken offline. It is all a start
  runs, so after a restart or a power failure the plant runs what ran before,
  whatever was saved since. A file copied there by hand does not open;
- `versions/` in the data folder holds every text a station was ever applied
  with, one file each, named by the station's id and the version's number. Like
  the audit trail it only grows, DataRelay deletes none, and it is not in a
  snapshot: a copy of the data folder keeps both;
- `drafts/` in the data folder holds, for each station, who saved its file since
  it was last applied and who approved it, and the `four-eyes.sealed` file is
  there while [four eyes](studio.md#four-eyes) are on, whatever it holds: a
  damaged one does not turn them off;
- a station gets there from the page, or from a JSON file with
  `DataRelay stations import <file | folder>`, signed in with an account that
  may edit the configuration: each file is saved as the page saves a station,
  under its file's name and in place of a station kept under that name, goes
  into the audit trail with what it changed, and is deleted once kept. What is
  not a station is refused and left as it is; a name another station already
  uses is saved and reported, and the command fails, since neither can be
  applied while both have it. Saving changes nothing that runs, nor what a
  restart runs: `DataRelay stations apply` does. A `*.json` left in the
  folder is not read, and is reported;
- a credential gets there from the page, or from the terminal with
  `DataRelay credentials set <name>`, which reads the connection string
  without echo (one line when piped in) and hands it to DataRelay, which seals
  it under the data key, with its provider (`--provider`, needed only where
  more than one is offered), into `credential-<NAME>.sealed` in `secrets/` of
  the data folder, and records the change in the audit trail. A name with
  anything but letters, digits and `_` or longer than 128, and a value that is
  empty or not a connection string, are refused. A station running with an
  earlier value keeps it until it is applied again. The commands go through
  the running DataRelay, so they serve a Windows service, a container and
  `--no-web` alike;
- a snapshot and a key copy are made on the page, or with
  `DataRelay snapshot export <file>` and `DataRelay key-copy export <file>`,
  each into a new file only its maker and the administrators read, under a
  password asked twice without echo (a snapshot with `--no-password` is
  sealed with the data key alone, and opens only beside it);
  `DataRelay snapshot import <file>` puts one aside for the next start, and at a first start
  `DataRelay setup restore <snapshot> <key copy>` brings an installation back.
  With a data key that will not open, `DataRelay key-copy restore <file>` and
  `DataRelay start-over` do what its page does, without the page's code from
  the data folder: only those who can read that folder reach the channel;
- the name of a `<id>.sealed` file stays readable on the disk, and is derived
  from the station's name;
- a station with errors, whose file will not open, with its credential missing
  or with a name another file already uses **stays out, and the others start**. What stayed out and
  why is in the log at startup and in `GET /api/configuration`;
- `--no-web` listens on no network port, for an IT department that does not want any:
  DataRelay then answers only on its **local channel**, a named pipe on
  Windows and the socket `channel/datarelay.sock` in the data folder on
  Linux. The channel is open in every phase of the start, with or without
  `--no-web`, and only the account DataRelay runs as and the system's
  administrators can open it; whoever does still signs in with a DataRelay
  account, except to create the first one or while the data key is locked or
  will not open, when nobody can. It is found from the data folder: on
  Windows the pipe's name is new at each start, and the file
  `channel\datarelay.pipe` says it, with the account it belongs to;
- the page answers in HTTP only on this PC (`http://localhost:5100`, or the
  port in `DATARELAY_PORT` when another program holds 5100); other computers
  reach it only when asked for and only over HTTPS (see below).

## Credentials and the data key

DataRelay is one program, the engine with its web studio, the same on the
bench and in the plant: a plant's configuration changes over time, and
sometimes the customer changes it. The connection string is not in the
station: the station names a credential (`database.credential`) and the value
comes only from what is kept encrypted with the data key, set on the
**Stations** page, under Databases, or with the command `DataRelay credentials set <name>`.
The data key is protected by DPAPI for the account DataRelay runs as on
Windows, and on Linux by a key that systemd or a container hands over, in the
file `datarelay-key-protector` of `$CREDENTIALS_DIRECTORY`. The private keys
of the certificates DataRelay makes for itself are kept under passwords drawn
from the data key, and the keys that sign the studio's sessions are encrypted
with it. If nothing keeps the data key, DataRelay does not start; if it will
not open, only the page that says why answers; with `--no-web`, only the key's
routes, on the local channel. A credential's name has only letters, digits and
`_`, and case does not tell names apart: `PlantDb` and `PLANTDB` are the same
credential. A credential is kept with the database provider it was set for,
and a station whose database is on another provider is refused when applied
and does not start.

## Variables

| Variable | What it sets |
| --- | --- |
| `DATARELAY_DATA` | The data folder: accounts, keys, credentials, sign-in locks, closed sessions, the audit log, the stations' versions, the HTTPS certificate, and in `protocols/` a folder for each protocol. By default `~/.local/share/DataRelay` on Linux and `%LocalAppData%\DataRelay` on Windows |
| `DATARELAY_CONFIG` | The stations' folder; by default `stations/` in the data folder |
| `DATARELAY_PORT` | The local port for plain HTTP, 5100 by default |
| `DATARELAY_LISTEN` | Where to listen on the network, HTTPS only; nothing opens without it |
| `DATARELAY_HTTPS_CERT`, `DATARELAY_HTTPS_KEY`, `DATARELAY_HTTPS_CERT_PASSWORD` | The company's HTTPS certificate, its key and their password |
| `DATARELAY_TRUSTED_PROXIES` | The reverse proxies whose `X-Forwarded-For` is believed |
| `DATARELAY_KEY_PAGES_ON_NETWORK` | The pages for a locked or lost data key served on the network too; off by default |

If another program already holds the page's port, DataRelay starts all the same
and its stations run: the log says which port (event 6031), and the page
answers there within seconds of that program letting it go. Until then
whatever answers at that address is not DataRelay, so type no password there;
the commands still work, since they go through the local channel.

## On the network

To open the studio to the network, say where to listen in `DATARELAY_LISTEN`:
`5443` (every interface), `10.0.5.12:5443` (one), `10.0.5.12` (port 5443).
Without the variable nothing opens. The HTTPS certificate is the company's
when `DATARELAY_HTTPS_CERT` names one (`.pfx`/`.p12`, with its password in
`DATARELAY_HTTPS_CERT_PASSWORD` if needed, or PEM, with the key in
`DATARELAY_HTTPS_KEY` if it is in a separate file and the key's password in
`DATARELAY_HTTPS_CERT_PASSWORD` if it is encrypted); otherwise DataRelay
creates its own in `https/` in the data folder and reuses it, renewing it only
when it is about to expire or when the machine changes name or an IPv4 address
that lasts. A new IPv6 address goes in at the next renewal, since any machine
of the network can give this one such an address. Addresses that change on
their own are not put in the certificate: link-local ones (169.254.x.x, fe80::), those of Hyper-V's
`vEthernet (Default Switch)` adapter and, on Windows only, IPv6 temporary
addresses. The browser warns about DataRelay's own: accept it only if the
SHA-256 fingerprint it shows is the one written in the log at startup. With
the company's certificate the browser does not warn and also receives HSTS
(the order to always come back over HTTPS). TLS 1.2 at least; the key exchange
that also holds against quantum computers is in
[cryptography.md](cryptography.md#quantum-computers).

## What to expect

DataRelay was measured against these targets on 8 December 2026, on a test
bench (an S7-1516-3 PN/DP V4.0 that is not a physical CPU, sampling and
publishing at 100 ms) and a SQL Server on the same computer. A bench is good
for comparing two versions of DataRelay; a real PLC and network give their own
figures.

| What | Target | Measured |
| --- | --- | --- |
| DataRelay's own time in a run of 100 `DInt` each way (the run less its waits on the PLC and the database), 99th percentile | 1 ms | 0.47 ms |
| An empty stored procedure, median | 2 ms | 0.5–0.6 ms |
| From the process launched to the studio answering, one station | 2 s | 1.4–1.6 s |
| From the process launched to 100 stations ready (PLC not counted) | 3 s | 0.7–2.1 s |
| Memory of one station after 10 000 runs (working set) | 150 MB | 154 MB with the measuring tool attached (about 4 MB of it), managed heap not growing |
| 100 stations waiting for a PLC that does not answer | 1% of a core and 1 MB each | 0.39% and 0.39 MB each |
| Ten stations at work on one PLC, each one's run against the same alone | within 10% | 7.3 ms against 7.5 |

The time a PLC sees from its start to the answer is mostly the time to see
the start (see [How long until a run starts](integrators.md#how-long-until-a-run-starts));
what one run can move, and at what cost, is on the protocol's page.

## Stopping

The service keeps running until it receives a stop signal (`Ctrl+C`,
`systemctl stop`, `docker stop`): each station connects to its PLC, arms its
transactions and, if the connection drops, retries by itself with a growing
wait without disturbing the others. Exit codes: `0` clean stop, `2` a start
refused: a wrong command line, proxy list, port, network address or HTTPS
certificate, or a data folder another process holds; the others,
and the commands', are in [docs/command-line.md](command-line.md#exit-codes).

**Times to know for the installation.** A transaction's run, with every
block and the answer to the PLC up to their timeouts, lasts at most one
minute: a transaction that could last longer is refused by the validation.
On shutdown the engine waits for the runs in flight at most 75 seconds, then
writes in the log what it could not wait for and exits. Whoever installs
DataRelay as a service must therefore give it at least 90 seconds to stop
(systemd's `TimeoutStopSec`, which by default is exactly 90).
