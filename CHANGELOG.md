# Changelog

Every change people who run DataRelay or program its PLCs and stored
procedures need to know about, newest first. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions
follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Before 1.0.0 a minor version may change the station file, the contract with
the PLC or the contract with the stored procedures, and earlier formats are
not read; each such change is listed under **Changed** with what to do.

## [Unreleased]

### Changed

- Wrong passwords no longer lock an address for 15 minutes after the third.
  Three for one name lock only that name at that address, and the lock grows
  from 1 to 15 minutes with each further one; ten from one address, or ten for
  one name, lock the address or the name in the same way. A mistyped password
  on a shared panel no longer keeps everybody out, and guessing from one
  address falls to about four tries an hour. Details in
  [access and audit](docs/access-and-audit.md#sign-in-locks-and-proxies).

## [0.1.1]

### Fixed

- Published from a clean checkout, or built as a container image, DataRelay
  opened a blank page: the page's scripts were in the folder but not served.
  Whoever built 0.1.0 and sees it builds 0.1.1 and installs it over; the data
  folder is not touched.

## [0.1.0]

The first public release: the engine, the web studio, the terminal commands
and the MCP server the [README](README.md) describes, running as a Windows
service, under systemd or in a container.

[Unreleased]: https://github.com/Neolympia/DataRelay/compare/v0.1.1...HEAD
[0.1.1]: https://github.com/Neolympia/DataRelay/releases/tag/v0.1.1
[0.1.0]: https://github.com/Neolympia/DataRelay/releases/tag/v0.1.0
