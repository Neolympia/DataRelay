# Getting started

From a clone to DataRelay running with the demo's stations, then how to
install it.

## What you need

- .NET SDK 11.0.101 or later (the version is pinned in `global.json`);
- Node.js 26, to build the page (CI uses the npm named in
  `src/DataRelay.WebStudio/web/package.json`);
- on Windows, Git Bash for the repository's scripts.

## Build and run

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

## Working on the page

To work on the page without building it every time, keep Vite's development
server running: it reloads by itself at every save and forwards `/api` and
`/hub` to the .NET process:

```bash
npm run dev --prefix src/DataRelay.WebStudio/web   # http://localhost:5173
```

## Installing

Releases carry the source, no program ready to install. To install it, publish
it: `dotnet publish src/DataRelay.WebStudio -c Release
-o <folder>` also builds the page and puts everything, the `DataRelay`
executable included, in that folder.

On Windows it runs as a service: [docs/windows-service.md](windows-service.md)
says how to install it under an account of its own, where its data and its
log go, and what happens when the computer is shut down rather than the
service stopped. On Linux it runs as a systemd service:
[docs/linux-service.md](linux-service.md) is the same guide for it. In a
Linux container it runs from the repository's `Dockerfile`:
[docs/container.md](container.md) says how, and how safe each way of
handing it the key that protects its data key keeps that key.
