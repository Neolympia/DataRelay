# Running DataRelay in a container

How to run DataRelay in a Linux container with Docker, and how safe each way
of handing it the key that protects its data key keeps that key. The commands run on the host,
with Docker and Docker Compose, or [rootless Podman](#rootless-podman), in a
folder that holds [`compose.yaml`](../compose.yaml), an example to adapt.

The image holds the program alone. It runs as a non-root account (1654), with
no shell and no package manager. Everything DataRelay keeps lives in one
volume, `/var/lib/datarelay`: stations, accounts, the audit log, credentials
and certificates, all encrypted with DataRelay's own data key. The key that
protects the data key arrives from outside, as it does under systemd. The studio is reached only over HTTPS, on port 5443. DataRelay is an
OPC UA client and opens no OPC UA port.

## 1. Get the image

On a Linux x64 computer, in a new folder to keep:

```bash
curl -fLO https://github.com/Neolympia/DataRelay/releases/latest/download/compose.yaml
docker compose pull
```

Docker Compose names the data volume after that folder: started from another
one, DataRelay would find an empty volume and start as a new installation.

`compose.yaml` names the image of its own release, by its exact version: no
`latest` is published, so an update never arrives by itself.
[Checking a download](getting-started.md#checking-a-download) says how to tell
that both are what the release made.

For a computer that is not x64, or to run what you changed, build the image from
a clone of the repository: it takes the same name.

```bash
docker compose build
```

The build publishes the page and the program from the repository. Nothing
outside the files the build needs enters it (see
[`.dockerignore`](../.dockerignore)).

## 2. The key that protects the data key

Everything DataRelay keeps encrypted opens with one random data key, which
DataRelay makes at its first start and keeps in the volume, encrypted under a
second key of 32 random bytes made once when installing. DataRelay reads that
second key from the file `datarelay-key-protector` in the folder named by
`CREDENTIALS_DIRECTORY`, which the image sets to `/run/secrets`, where Docker
and Kubernetes put secrets. It plays the part DPAPI plays on Windows.

**Keep the volume and the key apart.** Neither opens anything without the
other: a copy of the volume alone shows nothing but the public certificates
(see *What is not protected*), to anyone, its owner included, and the key
alone holds nothing.

How well the key is protected depends on where it comes from.

### From a secret

The way `compose.yaml` shows. Make the key next to it:

```bash
(umask 077 && head -c 32 /dev/urandom > datarelay-key-protector)
```

**The key lies in the clear in that file.** Docker hands a `file:` secret to
the container as it is, without encrypting it. Whoever can read the file has
the key: root, and every member of the `docker` group, which is worth root.
Whoever holds both that file and a copy of the volume can read everything,
including the audit log. Keep the file off the volume's backups, or encrypt
those backups. A Kubernetes Secret is protected as the cluster protects its
Secrets: in etcd, encrypted only if the cluster encrypts it, and readable by
every account that can read Secrets in the namespace.

The file has to be readable by the container's account, user ID 1654. On a
Linux host Docker keeps the host's owner and mode, so give the file to that
account with `sudo chown 1654 datarelay-key-protector`. Left to the host's
user at mode 0600, the container cannot read it and DataRelay logs event 6014.

### From systemd and the TPM

On a Linux host with systemd 254 or later, systemd can hold the key encrypted
for that machine, with its TPM if it has one, as in
[linux-service.md](linux-service.md#5-make-the-key-that-protects-the-data-key),
and hand it to a unit that starts the container, in a folder mounted
read-only as `/run/secrets`. The key lies in the clear only in memory while
the container runs, never on the disk. Make the key as that section says,
then an account for the container, whose user ID must be the container's:

```bash
sudo useradd --system --uid 1654 --no-create-home --shell /usr/sbin/nologin datarelay-ct
```

The unit runs `docker run` as that account, so the credential file systemd
puts in `$CREDENTIALS_DIRECTORY` belongs to it and the container's account
can read it. The Docker daemon, in the host's namespace, sees that folder.
`/etc/systemd/system/datarelay-container.service`, with the image
already there ([section 1](#1-get-the-image)):

```ini
[Unit]
Description=DataRelay in a container
Requires=docker.service
After=docker.service network-online.target
Wants=network-online.target

[Service]
User=datarelay-ct
SupplementaryGroups=docker
ImportCredential=datarelay-key-protector
ExecStartPre=-/usr/bin/docker rm -f datarelay
ExecStart=/usr/bin/docker run --rm --name datarelay --hostname datarelay \
  -v datarelay-data:/var/lib/datarelay \
  -v ${CREDENTIALS_DIRECTORY}:/run/secrets:ro \
  --read-only --cap-drop ALL --security-opt no-new-privileges:true \
  -e DATARELAY_KEY_PAGES_ON_NETWORK=true -p 5443:5443 \
  ghcr.io/neolympia/datarelay:0.2.1
ExecStop=/usr/bin/docker stop -t 80 datarelay
TimeoutStopSec=90
Restart=on-failure

[Install]
WantedBy=multi-user.target
```

**Membership of the `docker` group is worth root**: whoever can start that
unit's commands controls the host. The unit's account has no login and no
password, and only root changes the unit. Tried on 23 November 2026 with
Docker 29.9 and systemd 259: the container read the key, started, stopped
in under a second with `systemctl stop`, and `docker exec datarelay
/app/DataRelay state` reached it, and port 5443 answered on the host.
With the key passwords on, a restart of the unit left DataRelay locked, its
unlocking page answered on 5443, and `docker exec -it datarelay
/app/DataRelay unlock` opened it (exit code 7 for a wrong password). This
unit is for Docker: with [rootless Podman](#rootless-podman) it has not been
tried.

### Key passwords

The [key passwords](windows-service.md#key-passwords)
work over a handed-over key as on Windows: with them on, the data key is kept
under the administrators' passwords, and the handed-over key opens nothing
alone.

In other installations it is turned on, and unlocked after a restart, only on
the computer DataRelay runs on. Here that computer is the container, which
nobody reaches, so `compose.yaml` sets `DATARELAY_KEY_PAGES_ON_NETWORK` to
`true`. Then an administrator turns the passwords on from the **Backup** page at
`https://<host>:5443`, with their own password typed again. After a restart, the
page that unlocks answers at the same address.

That page cannot show DataRelay's own HTTPS certificate, since its key opens
only under the data key. It shows a certificate made for that start only,
never written to disk. Event 6024 in the log gives its SHA-256 fingerprint:
compare it with the browser's before you type a password. With
the plant's own certificate (`DATARELAY_HTTPS_CERT`), the page shows that one
(event 6023).

With the variable on, anyone who reaches port 5443 reaches that page, but it
tries no password without the code DataRelay writes to its data folder at
each start that finds the key locked: ten random characters, copied out as
in [Start it](#3-start-it-and-create-the-first-account) below. A wrong code
is refused and not counted. A wrong password is answered more and more
slowly, and the wait holds for the page and `DataRelay unlock` alike. The
page also shows the paths of the data folder it names. Reach port 5443 only
from the plant's network.

To unlock from the host's terminal instead, run the command inside the
container:

```bash
docker compose exec datarelay /app/DataRelay unlock
```

It asks for an administrator's name and password, without echo, and sends
them to DataRelay over its local channel in the data folder, so it needs no
port. A wrong answer ends it with the message the page shows and exit code
7: run it again.

### What is not protected

- The key in the clear inside the running container, in `/run/secrets`:
  whoever controls Docker on the host can read it, by copying it out of the
  container or mounting the same secret in another.
- The public certificates in `protocols/opcUa/` in the volume, the trusted PLC
  certificates included. They are not secret, but they show which PLCs
  DataRelay trusts.

## 3. Start it and create the first account

```bash
docker compose up -d
docker compose logs datarelay
```

The log gives the SHA-256 fingerprint of DataRelay's own HTTPS certificate,
to compare with the one the browser shows at `https://<host>:5443`. On a
fresh installation it also gives the one-time code for the first account.
The log also says to open `http://localhost:5100` on this machine, but port
5100 answers only inside the container, so nobody can reach it: use the
code.

`compose.yaml` explains its own settings: why the container keeps one host
name, why it is given 90 seconds to stop, and how it restarts. Docker cannot
spare exit code 2, a mistake in the settings, so it starts DataRelay again
and again, at longer and longer intervals. Look for event 6008 in the log.

Without the key file, or with one of the wrong size, DataRelay still starts,
but nothing can be read: no station runs and nobody can sign in. The log
says so as event 6014, with the reason. Nothing is lost: put the right file
back and restart the container. With another key in its place the data key
will not open (event 6010): put it back from a key copy, or start over. Both
are done on the page at `https://<host>:5443`, under the certificate made for
that start (see [Key passwords](#key-passwords)), or from a terminal (below),
which needs no code. The page asks for the start-over code, which DataRelay
writes to its data folder at each start that finds the key unreadable. The
image has no shell, so copy the code out to read it:

```bash
docker compose cp datarelay:/var/lib/datarelay/start-over-code.txt .
```

Delete the copy once used. A new code is written at each such start.

## 4. Commands

The commands of [linux-service.md](linux-service.md#5-make-the-key-that-protects-the-data-key)
(sections 5 and 6) run as the container's own account, with the key handed
over. The terminal's commands, which reach the running DataRelay over its
local channel, run in its container with `docker compose exec`, or in a
second container of the same service with `docker compose run --rm`, which
reaches the socket on the shared data volume and can be given a file of the
host, mounted ([command-line.md](command-line.md)). `-T` lets a command read
from a pipe.

A connection string, asked without echo, set by a DataRelay account allowed
to manage credentials. The name is the one the station's
`database.credential` gives:

```bash
docker compose exec datarelay /app/DataRelay credentials set PlantDb
```

The logs with each alias resolved, by an account that [may resolve
them](command-line.md#log-aliases); the file has to be readable by user ID 1654:

```bash
docker compose logs --no-log-prefix datarelay > datarelay.log
docker compose run --rm -v "$PWD/datarelay.log:/datarelay.log:ro" datarelay aliases /datarelay.log --account auditor
```

To bring in stations written as JSON files, mount their folder in a second
container of the service and import it from there: the running container's
own files cannot be written, `/tmp` included. Each file is saved as the page
saves a station and deleted once kept, so the folder has to be writable by
user ID 1654:

```bash
docker compose run --rm -v "$PWD/incoming:/incoming" datarelay stations import /incoming
```

## The key copy and the snapshot

The [key copy](windows-service.md#the-key-copy) and the
[snapshot](windows-service.md#the-snapshot) are made on the **Backup**
page, as anywhere. Here `docker compose restart datarelay` is the
restart a snapshot asks for.

A key copy holds the data key, under a password of your own, and never the
key the secret hands over. When the data key will not open under a new key file,
put it back with `DataRelay key-copy restore` in a second container of the
same service, with the copy mounted read-only: the command reaches the
running DataRelay over its local channel, whose socket is on the shared data
volume, so nothing is copied into the running container. It asks for the
copy's password without echo, and DataRelay checks that the copy's key opens
what is kept, puts it in place under the key handed over now and sets aside
the one that would not open; the audit log records it as done from a terminal on the local
channel. Then restart DataRelay:

```bash
docker compose run --rm -v "$PWD/DataRelay-host-date.drkey:/copy.drkey:ro" datarelay key-copy restore /copy.drkey
docker compose restart datarelay
```

The password is asked at the terminal, so do not add `-T` or pipe it. It
exits 0 with the key back and 7 when DataRelay refuses, saying why: for
example a wrong password, a file that is no key copy, a copy of another
installation, or a data key that opens already. Without a copy,
`docker compose exec datarelay /app/DataRelay start-over` starts over. On a
Linux host the copy has to be readable by user ID 1654, as above.

To move an installation to a new host, make a new key file there, and choose
**Restore a snapshot** at the first start, with the snapshot and its key
copy.

The snapshot holds where the audit log is copied to, not the audit log
itself, nor the stations' versions: keep a copy of the volume for them, apart
from the key file, since with that file it reads everywhere.

## Rootless Podman

`compose.yaml` runs under Podman without root as under Docker, with one
difference: user ID 1654 in the container is another ID on the host, one of
the IDs set aside for your account. Give the key file, and any file or
folder you mount for a command, to that ID through Podman:

```bash
podman unshare chown 1654 datarelay-key-protector
```

Left to your account, the container cannot read it and DataRelay logs event
6014; `sudo chown 1654`, the way for Docker, gives it to an ID the container
does not have. The commands of section 4 run
the same way, with `podman exec` or `podman run --rm` on the same volume in
place of the `docker compose` forms.

Rootless Podman may also hide where a request comes from, and show DataRelay
one address for every computer of the network: ten wrong passwords from any of
them then lock the page for all, for up to 15 minutes at a time, and the audit
trail names that one address. Look at the address of your own sign-in on the
**Audit log** page: if it is not your computer's, put a reverse proxy in front
([sign-in locks and proxies](access-and-audit.md#sign-in-locks-and-proxies)).

Tried on 23 November 2026 with Podman 5.7, rootless, with Docker Compose
pointed at Podman's socket (`systemctl --user start podman.socket`, then
`DOCKER_HOST=unix://$XDG_RUNTIME_DIR/podman/podman.sock`), and with
`podman run` and a Podman secret: the image built, the container read the key,
the first account was made with `podman exec`, the key passwords were
unlocked from a second container on the volume, and `podman stop` stopped it
cleanly (exit code 0). Not tried: `podman compose` with another provider,
starting it with the machine (a rootless container needs `loginctl
enable-linger` for that), and the key held by systemd.

## PROFINET DCP in the search of devices

The search of devices asks each address, and works as `compose.yaml` stands.
On Docker's own network it goes through the container's network, not the
host's: give the plant's addresses as ranges.

Finding the PLCs on the cable with
[PROFINET DCP](pieces/profinet.md#on-the-cable), those with no address
included, takes the host's network, since DCP does not pass Docker's bridge,
and `CAP_NET_RAW`. `cap_add` alone does not give it: the container does not
run as root, so Docker only allows the capability, and the program's file has
to carry it. A second image does that. `Dockerfile.raw`:

```dockerfile
FROM debian:trixie-slim AS raw
RUN apt-get update && apt-get install -y --no-install-recommends libcap2-bin
COPY --from=ghcr.io/neolympia/datarelay:0.2.1 /app/DataRelay /app/DataRelay
RUN setcap cap_net_raw=ep /app/DataRelay

FROM ghcr.io/neolympia/datarelay:0.2.1
COPY --from=raw /app/DataRelay /app/DataRelay
```

```bash
docker compose -f compose.yaml pull
docker build -t datarelay-raw - < Dockerfile.raw
```

`compose.override.yaml`, which `docker compose up -d` reads with
`compose.yaml`:

```yaml
services:
  datarelay:
    image: datarelay-raw
    build: !reset null
    network_mode: host
    ports: !reset []
    cap_add:
      - NET_RAW
```

At each update, write the new version in both `compose.yaml` and
`Dockerfile.raw` and run these two commands again, then
`docker compose up -d`. Without `cap_add` the second image
does not start ("operation not permitted"); `no-new-privileges` stays on.

**What it costs.** Whoever takes the container over can read every frame that
reaches the host's networks, and send frames and packets under any address.
On the host's network nothing keeps the container from the host's own ports
either, those on loopback included, and the studio's port 5100 is then the
host's: whoever is on the host counts as on DataRelay's own computer.
Where the search by address is enough, leave all this out.

Tried on 25 November 2026 with Docker 29.9 (Docker Desktop): the request left
the interface of Docker's own Linux machine, and without the second image the
search said the permission was missing. Docker Desktop's host network is that
machine's, not the computer's, so it reaches no plant's cable. Not tried: a
Linux host with a PLC on its cable, and rootless Podman.

## Updating and removing

Read the [changelog](../CHANGELOG.md) first: before 1.0.0 an update may ask for
something to be done. Then, in the same folder, write the new version in
`compose.yaml`, or download the new release's file over it if you had changed
nothing. With the second image of the section above, go on as it says;
otherwise:

```bash
docker compose pull
docker compose up -d
```

The new container keeps the volume and the host name, so it keeps the data
and DataRelay's HTTPS certificate. `docker compose down` removes the
container and keeps the volume. `docker compose down --volumes` also deletes
the volume, and with it the audit log, which cannot be recovered.
