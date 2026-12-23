# Running DataRelay as a systemd service

How to install DataRelay on a Linux machine so that it starts with the machine,
runs under an account of its own and stops cleanly. Commands that change the
machine start with `sudo`; the publish step runs on the build computer.

When systemd starts it, DataRelay tells systemd when it is ready and when it
is stopping (`Type=notify`). Its log goes to the journal, each line with its
severity. Started from a terminal, it logs to the terminal. To run it in a
container instead, see [container.md](container.md).

## 1. Install the program

DataRelay needs the ASP.NET Core Runtime 11 on the machine. Publish it on the
build computer, with the unit in the same folder. The publish builds the page
too, so it needs Node.js, and is compiled ahead of time for the system it runs
on: on another, add `-r linux-x64` (or `-r linux-arm64`).

```bash
dotnet publish src/DataRelay.WebStudio -c Release -o publish
cp scripts/datarelay.service publish/
```

Then copy the folder to the machine:

```bash
sudo cp -r publish /opt/datarelay
sudo chmod -R a+rX,go-w /opt/datarelay
```

Only root can change the files under `/opt`, so neither the service nor anyone
who takes it over can replace the program.

## 2. Create the account

```bash
sudo useradd --system --home-dir /var/lib/datarelay --no-create-home --shell /usr/sbin/nologin datarelay
```

The account has no password and cannot log in. systemd creates its home, the
data folder, at the first start.

## 3. Create the service

[`scripts/datarelay.service`](../scripts/datarelay.service) is the unit:

```bash
sudo install -m 644 /opt/datarelay/datarelay.service /etc/systemd/system/datarelay.service
sudo systemctl daemon-reload
```

- It restarts 10 seconds after a crash, however many times it takes. It does
  not restart after exit code 2, a mistake in the settings, which trying again
  cannot mend. It does restart after exit code 3, which a restore at the first
  start uses so that the next start puts the snapshot in place.
- The service runs with no capabilities, and writes only to its data folder
  and to a private temporary folder. One part of the search of devices needs
  a capability more, which is [yours to give](#profinet-dcp-in-the-search-of-devices).
- `TimeoutStopSec=90` has to stay above the engine's own limit: 75 seconds for
  the runs in flight, plus a margin of 5.
- For the engine without the web studio, for a site whose IT allows no
  listening port, run `sudo systemctl edit datarelay` and add the lines below,
  then restart the service. The first `ExecStart=` clears the unit's own.

  ```ini
  [Service]
  ExecStart=
  ExecStart=/opt/datarelay/DataRelay --no-web
  ```

## 4. Settings

The [variables](running.md#variables) go in `/etc/datarelay/datarelay.env`,
one `NAME=value` per line, which the service reads if the file exists. It holds
no connection string: those are kept encrypted (step 5):

```bash
sudo install -d -m 700 /etc/datarelay
sudo touch /etc/datarelay/datarelay.env
sudo chmod 600 /etc/datarelay/datarelay.env
sudo nano /etc/datarelay/datarelay.env
```

```text
DATARELAY_LISTEN=5443
```

They are read when the service starts: restart it after a change. A value
holding a quote or a backslash goes in single quotes.

If another program on the machine already uses port 5100, add
`DATARELAY_PORT=5110` (any free port number) and open the studio at that port.

**The file may hold the HTTPS certificate's password
(`DATARELAY_HTTPS_CERT_PASSWORD`): only root may read it.** Do not put it in the
unit's `Environment=` lines, which any local user can read with `systemctl
show`. Connection strings are set under Databases, on the Stations page, or with
`DataRelay credentials set` (next step), and kept encrypted with the key of the
next step.

## 5. Make the key that protects the data key

Everything DataRelay keeps encrypted (stations, credentials, accounts and
settings) opens with one random data key, which DataRelay makes at its first
start in the data folder. There it is encrypted under a second key, which
systemd holds encrypted for this machine and hands to the service at each
start; the service itself cannot read systemd's encrypted copy. Neither the
data folder nor that key opens anything alone. It takes systemd 254 or later:

```bash
sudo install -d -m 700 /etc/credstore.encrypted
head -c 32 /dev/urandom | sudo systemd-creds encrypt --with-key=tpm2+host --name=datarelay-key-protector - /etc/credstore.encrypted/datarelay-key-protector
```

`--with-key=tpm2+host` binds the key to the machine's TPM and to systemd's
own key on its disk, `/var/lib/systemd/credential.secret`: a stolen disk
opens nothing without the TPM it came from. Left to choose by itself,
`systemd-creds` takes the same on a machine with a TPM, but on one without
it falls back to the key on the disk alone, silently, and a copy of the disk
then opens everything. With the option, a machine without a TPM refuses
instead ("Failed to create TPM2 context", exit code 1). `systemd-analyze
has-tpm2` says whether the machine has one.

Without a TPM, choose knowingly:

- with the disk encrypted (LUKS, say, unlocked at boot by a password or a
  key server), use `--with-key=host`: the key on the disk is then as safe
  as the disk's encryption;
- or turn on the [key passwords](windows-service.md#key-passwords), below,
  so that nothing on the disk opens the data key without an administrator.

Without either, a copy of the disk is all it takes to read everything
DataRelay keeps.

Keep this file as carefully as the data itself. Without it the service still
starts, but nothing can be read: no station runs, nobody can sign in, and the
studio shows only a page that says so, on this machine (event 6014, with the
reason). Nothing is lost: put the file back and restart the service. With
another key in its place the data key will not open (event 6010), as when a
Windows data folder is copied to another computer: put the data key back from
a key copy, or start over, on that page or from a terminal, as below.

Make a [key copy](windows-service.md#the-key-copy) on the **Backup** page
(**Export the key copy**): it holds the data key, encrypted under a password of
your own, and never the key systemd hands over. The page shown while the data
key will not open puts it back, as on Windows, and so does
`DataRelay key-copy restore` from a terminal, the way for a service run with
`--no-web`. The command reaches the running service over its local channel,
run as the service like `unlock` below; it asks for the copy's password
without echo, and the service checks that the copy's key opens what is kept,
puts it in place under the key handed over now and sets the old one aside. No
code is asked: the channel opens only to the service's account and root, who
can read it. The audit log records it as done from a terminal on the local
channel. The copy has to be readable by the service's account:

```bash
sudo install -o datarelay -g datarelay -m 600 DataRelay-host-date.drkey /var/lib/datarelay/
sudo systemd-run --pty --wait --quiet --uid=datarelay \
  --setenv=DATARELAY_DATA=/var/lib/datarelay \
  /opt/datarelay/DataRelay key-copy restore /var/lib/datarelay/DataRelay-host-date.drkey
sudo rm /var/lib/datarelay/DataRelay-host-date.drkey
sudo systemctl restart datarelay
```

Without a copy, `DataRelay start-over`, run the same way, starts over. Either
exits 0 when done and 7 when DataRelay refuses, saying why: for example a
wrong password, a file that is no key copy, a copy of another installation,
or a data key that opens already.

The [key passwords](windows-service.md#key-passwords)
work here as on Windows: with them on, the key systemd hands over opens
nothing alone, and an administrator unlocks the data key after each restart
on the page on this machine, with the code DataRelay writes to its data
folder, from another computer where
`DATARELAY_KEY_PAGES_ON_NETWORK` is `true` (see
[container.md](container.md#key-passwords)), or from a terminal here. The
local channel is open only to the service's account and root, so run the
command as the service, with its data folder:

```bash
sudo systemd-run --pty --wait --quiet --uid=datarelay \
  --setenv=DATARELAY_DATA=/var/lib/datarelay /opt/datarelay/DataRelay unlock
```

With the passwords on, the service stays `activating` after a restart until
an administrator unlocks it, however long that takes: the unit sets
`TimeoutStartSec=infinity`, since the default of 90 seconds would kill it and
start it again for as long as nobody types a password. `systemctl restart`
waits too: unlock from another terminal, or use `--no-block`.

Stations written as JSON files and connection strings can also come from a
terminal, without the studio (the way for a service run with `--no-web`),
once the service runs (step 6) and its first account exists. The commands
reach it over its local channel, run as the service like `unlock` above, and
sign in with a DataRelay account whose role allows the change; the audit
trail records it. `accounts recover`, for
[an owner's forgotten password](access-and-audit.md#a-forgotten-password), is
run the same way and signs in with no account.

For stations, put the files in a folder the service's account can read and
write: each is saved as the page saves a station, under its file's name, and
deleted once kept.

```bash
sudo install -d -o datarelay -g datarelay -m 700 /var/lib/datarelay/incoming
sudo systemd-run --pty --wait --quiet --uid=datarelay \
  --setenv=DATARELAY_DATA=/var/lib/datarelay \
  /opt/datarelay/DataRelay stations import /var/lib/datarelay/incoming
```

A connection string is asked without echo. The name is the one the
station's `database.credential` gives:

```bash
sudo systemd-run --pty --wait --quiet --uid=datarelay \
  --setenv=DATARELAY_DATA=/var/lib/datarelay \
  /opt/datarelay/DataRelay credentials set PlantDb
```

From then the logs hide the new server's and database's names behind
aliases; a station running with an earlier value keeps it until it is
applied again (`DataRelay stations apply`).

## 6. Start it and create the first account

```bash
sudo systemctl enable --now datarelay
journalctl -u datarelay -n 20 --no-pager
```

The log at startup says how many stations are ready and which were left out
and why. On a fresh installation it also gives the one-time code to create the
first account from another computer; on this machine, open
<http://localhost:5100> (or the port in `DATARELAY_PORT`) and no code is
needed. When the studio listens on the network, the log gives the SHA-256
fingerprint to compare with the one the browser shows.

`journalctl -u datarelay -p warning` shows the warnings and errors alone. The
unit keeps out the information lines of the web server, a few for every
request: to see them, add `Logging__LogLevel__Microsoft=Information` to the
settings file and restart the service. They never give the request's path,
which may name a station, a credential or an account, and the web server
writes nothing below Information whatever the settings ask, since below it
the path is in most of its lines.

Once the data key opens, the journal names no station, transaction, PLC, SQL
server, database, login, procedure, client address or syslog server: each
appears as an alias such as `alias-3f9a2c1e`, the same for the same value while
the key stays the same. To read the values back, write the lines into a file and
run `DataRelay aliases` on it as root: the running service tells each alias back
with its own dictionary, over its local channel, once an account that [may
resolve them](command-line.md#log-aliases) has signed in:

```bash
sudo journalctl -u datarelay -n 200 --no-pager > datarelay.log
sudo env DATARELAY_DATA=/var/lib/datarelay /opt/datarelay/DataRelay aliases datarelay.log --account auditor
```

The same can be done by pasting the lines on the studio's **Log aliases**
page, under **Audit**. Either way the audit log records which aliases were resolved, never
their values. What is logged before the key opens stays as it
was written, and so does a name DataRelay has not met yet. While the data key
will not open, logs stay in the clear and no alias can be resolved, but no
name of the plant can be read either: every one is kept under that key.
`localhost`, loopback addresses, `0.0.0.0` and `::` are never hidden: they name
this machine, not the plant, so DataRelay's lines about its own ports stay
readable.
A name shorter than three characters (a station called `L1`) is hidden only
when logged in a message's own named field, not in free text, where it would
also replace every word that matches it. If the dictionary that tells aliases
back will not open, DataRelay moves it beside itself under a dated name
(`log-aliases.sealed.unreadable-<UTC date and time>`) and starts a new one
(warning event 6018): aliases in older lines can then no longer be told
back. A dictionary that cannot be read at all, locked or out of reach,
stays where it is (event 6019).

A setting DataRelay cannot use (a wrong `DATARELAY_PORT` or
`DATARELAY_LISTEN`, an unreadable certificate) stops it before the engine
starts. `systemctl start` then fails, and the reason is in the journal as an
error, event 6008, "DataRelay did not start: …".

## Where the data is

The data folder is `/var/lib/datarelay`: the stations (`stations/`), the
accounts, the audit log, the keys and the certificates (`protocols/opcUa/`). Only the
service and root can open it.

**A copy of the folder does not move DataRelay to another computer.** Its data
key opens only with `datarelay-key-protector`, which is outside the folder, in
`/etc/credstore.encrypted`, and bound to this machine: neither the folder nor
that file opens anything alone. A [snapshot](windows-service.md#the-snapshot)
undoes changes on this machine; here `systemctl restart datarelay` is the
restart it asks for. It is sealed with the data key. To move an installation
to another machine, make the key of section 5 there, then choose **Restore a
snapshot** at the first start, with the old installation's snapshot and key
copy.

A copy of the folder is still how you keep the audit log and the stations'
versions, which the snapshot does not hold: guard it as carefully as the folder
itself, since it records who did what. Both are encrypted with the data key, so
they read only with that key; the copy of the audit log on a syslog server (see
[the audit trail](access-and-audit.md#a-copy-on-another-machine)) reads anywhere.

The keys that sign the studio's sessions are encrypted with the data key, and
the private keys of the certificates DataRelay makes for itself are kept under
passwords drawn from it. The data key in the data folder is encrypted under
the key systemd hands over, so a copy of the folder carries no usable key. The
public certificates in `protocols/opcUa/`, the trusted PLC certificates included, are not
encrypted: they are not secret, but they show which PLCs DataRelay trusts.

## The studio on the network

With `DATARELAY_LISTEN` set, open the port in the firewall too, if the machine
has one. With `ufw`:

```bash
sudo ufw allow 5443/tcp
```

## PROFINET DCP in the search of devices

The search of devices asks each address, and needs nothing more for that.
Finding the PLCs on the cable with
[PROFINET DCP](pieces/profinet.md#on-the-cable), those with no address
included, takes Ethernet frames, which the unit does not allow: the window
marks PROFINET as not active, "Network permission missing". To allow them,
run `sudo systemctl edit datarelay`, add the lines below, then restart the
service:

```ini
[Service]
AmbientCapabilities=CAP_NET_RAW
CapabilityBoundingSet=CAP_NET_RAW
RestrictAddressFamilies=AF_PACKET
```

All three are needed: without the last the capability is there but the
sockets are still refused.

**What it costs.** With `CAP_NET_RAW` whoever takes the service over can read
every frame that reaches this machine's networks, and send frames and packets
under any address, a forged PLC's included. The rest of the unit's isolation
stays. Where the search by address is enough, leave it out; or give it while
stations are being made, then take it back with `sudo systemctl revert
datarelay`, which removes every change made with `systemctl edit`, a
`--no-web` one included.

The lines were tried on 25 November 2026 with the unit under systemd 259, in
a container, with a program that opens such a socket; the installed service
searching a real cable was not.

## Stopping, and shutting the computer down

`systemctl stop` and an update let every run in flight finish and answer its
PLC. The engine waits at most 75 seconds, then logs what it could not wait for
and exits. systemd waits for it, for up to the unit's 90 seconds, and then
kills it.

Shutting the computer down is expected to behave the same, but this has not
been tried. Before a planned restart,
stop the service first.

## Updating and removing

```bash
sudo systemctl stop datarelay
sudo rm -rf /opt/datarelay
sudo cp -r publish /opt/datarelay
sudo chmod -R a+rX,go-w /opt/datarelay
sudo install -m 644 /opt/datarelay/datarelay.service /etc/systemd/system/datarelay.service
sudo systemctl daemon-reload
sudo systemctl start datarelay
```

To remove it, keeping the data:

```bash
sudo systemctl disable --now datarelay
sudo rm /etc/systemd/system/datarelay.service
sudo systemctl daemon-reload
sudo rm -rf /opt/datarelay
```

The data folder, `/etc/datarelay` and the `datarelay` account stay. The data
folder holds the audit log, which cannot be recovered once deleted, so copy it
first. To remove everything:

```bash
sudo rm -rf /var/lib/datarelay /etc/datarelay
sudo userdel datarelay
```
