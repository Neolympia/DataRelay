# Getting started

How to install DataRelay, how to check what you downloaded, a first station,
and how to build it from its source.

## Installing

| On | What to take | The guide |
| --- | --- | --- |
| Windows (x64) | `DataRelay-X.Y.Z-win-x64.zip` from the [latest release](https://github.com/Neolympia/DataRelay/releases/latest); one script installs it as a service, and updates it | [windows-service.md](windows-service.md) |
| Linux (x64), in a container | The image `ghcr.io/neolympia/datarelay:0.2.1`, started with the release's `compose.yaml` | [container.md](container.md) |
| Linux, as a systemd service | No program is released for it: it is [built from the source](#building-from-the-source) | [linux-service.md](linux-service.md) |

Each guide says where the data and the log go, how safe the key that protects
the data is kept, and how to update and remove DataRelay.

## Checking a download

The program is not signed with Authenticode: Windows names no publisher for
it, and a computer that runs only signed programs refuses it. Two other checks
say what you have.

**Did it arrive whole?** The release's notes end with the SHA-256 of every
file and of the image. Compare it with your copy's (for the image, what
follows `sha256:`), on Windows:

```powershell
Get-FileHash .\DataRelay-X.Y.Z-win-x64.zip
```

on Linux:

```bash
sha256sum compose.yaml
docker image inspect --format '{{index .RepoDigests 0}}' ghcr.io/neolympia/datarelay:0.2.1
```

**Was it made from this repository?** GitHub signs a statement of origin for
each file and for the image when its release workflow makes them. The
[GitHub CLI](https://cli.github.com), signed in, checks it:

```bash
gh attestation verify DataRelay-X.Y.Z-win-x64.zip --repo Neolympia/DataRelay
gh attestation verify oci://ghcr.io/neolympia/datarelay:0.2.1 --repo Neolympia/DataRelay
```

It fails for a file changed after the release, or made anywhere else, even
when the page it came from gives a SHA-256 that matches.

## A first station

Start from the station shown in the [README](../README.md#a-station), or
from the complete file with two transactions in
[`samples/station.example.json`](../samples/station.example.json), and import
it with `DataRelay stations import` or paste it into the studio's editor. The
[integrators' guide](integrators.md) says what the PLC program and the stored
procedures must do. Then, to have it run:

1. set in the PLC what [the OPC UA page](pieces/opcua.md#preparing-an-s7-1500)
   says;
2. add the station's database on the Stations page, under the name its
   `credential` gives, or give the station one already there;
3. apply the station: saved, it is only a file;
4. on the PLC certificates page, compare the fingerprint of the certificate
   the PLC presented with the PLC's own, and trust it;
5. have the PLC trust DataRelay's certificate.

## Building from the source

### What you need

- .NET SDK 11.0.101 or later (the version is pinned in `global.json`);
- Node.js 26, to build the page (CI uses the npm named in
  `src/DataRelay.WebStudio/web/package.json`);
- on Windows, Git Bash for the repository's scripts.

### Build and run

From a clone of the repository:

```bash
npm ci --prefix src/DataRelay.WebStudio/web
npm run build --prefix src/DataRelay.WebStudio/web

# Only on Linux, outside a service: hand over the key that protects the
# data key, the way systemd would. Every terminal that starts DataRelay needs
# the variable; the key is made once, since with another one nothing opens.
export CREDENTIALS_DIRECTORY="$HOME/.datarelay-key"
install -d -m 700 "$CREDENTIALS_DIRECTORY"
[ -e "$CREDENTIALS_DIRECTORY/datarelay-key-protector" ] ||
  head -c 32 /dev/urandom > "$CREDENTIALS_DIRECTORY/datarelay-key-protector"

dotnet run --project src/DataRelay.WebStudio

# From a second terminal, while DataRelay runs: make the first account, then
# bring the demo in; the import deletes each file once kept, so give it a copy.
cp -r samples/demo "$HOME/datarelay-demo"
dotnet run --project src/DataRelay.WebStudio -- setup
dotnet run --project src/DataRelay.WebStudio -- stations import "$HOME/datarelay-demo"
```

Then open <http://localhost:5100>. Give the path to import as an absolute path:
for a web project `dotnet run` moves into the project's folder. The stations land
in `stations/` in the data folder. The demo is there to look around in the
studio and its editor: it names a PLC and a database that do not exist, so it
runs nothing.

To install what you built, `dotnet publish src/DataRelay.WebStudio -c Release
-o <folder>` builds the page too and puts everything, the `DataRelay`
executable included, in that folder. Each guide above says what to do with it.

### Working on the page

To work on the page without building it every time, keep Vite's development
server running: it reloads by itself at every save and forwards `/api` and
`/hub` to the .NET process:

```bash
npm run dev --prefix src/DataRelay.WebStudio/web   # http://localhost:5173
```
