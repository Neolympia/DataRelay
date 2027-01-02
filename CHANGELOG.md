# Changelog

Every change people who run DataRelay or program its PLCs and stored
procedures need to know about, newest first. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions
follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Before 1.0.0 a minor version may change the station file, the contract with
the PLC or the contract with the stored procedures, and earlier formats are
not read; each such change is listed under **Changed** with what to do.

## [Unreleased]

## [0.2.1]

### Added

- DataRelay no longer has to be built to be installed: each release carries a
  program for Windows (x64), in a zip, and a container image for Linux (x64),
  `ghcr.io/neolympia/datarelay`, with the `compose.yaml` that starts it. Both
  were installed or started, and their page opened, before they came out. The
  release's notes give the SHA-256 of each, and GitHub signs a statement of
  where it was made; the program is not signed with Authenticode. See
  [getting started](docs/getting-started.md).
- On Windows, `install-service.ps1` installs DataRelay as a service in one
  command, or updates it: the service stops only while the program is
  swapped, and the old program is kept beside the new one.

### Changed

- `docker compose build` names the image `ghcr.io/neolympia/datarelay` with
  the version as its tag, no longer `datarelay`. A systemd unit or a
  `Dockerfile.raw` made from [the container guide](docs/container.md) still
  names the old one, and would go on running the version before: change the name
  there when updating.

### Fixed

- On Windows, the program copied under `C:\Program Files` by hand, as the
  guide said, could be changed by the account that copied it even when not
  running as administrator. `install-service.ps1` leaves it to administrators
  alone, on an installation already there too.
- The studio showed why a run failed only as far as the PLC's `ErrorMessage`
  tag held it, and nothing at all for a transaction without that tag. It now
  shows the whole message, on the page and with `DataRelay state`.
- A computer's clock put back lengthened the wait after five database logins
  refused to one account.

## [0.2.0]

### Added

- Every time a station is applied, its text is kept as a numbered version, with
  who applied it, when and why, and a station can be taken back to any of them:
  from its page, under **Versions**, where each is first compared with what
  runs or with the saved file; from the terminal, with
  `DataRelay stations versions`; from the API and through MCP. Going back
  leaves the saved file as it is, makes a new version, and has an entry of its
  own in the audit trail.
  Versions start with the first time a station is applied after updating.
  Details in [the studio](docs/studio.md#changing-stations-while-running).

- **Four eyes**, off until an owner turns them on, on the **Users** page or with
  `DataRelay four-eyes on`: a station's saved file is then applied only once
  somebody who did not save it has approved it, in the window that shows what it
  would change. Integrators and above approve, and whoever has the new **Approve
  stations** permission; never a key, nor an AI, and what one of those saved has
  first to be saved again by a person. Going back to a version needs no
  approval; restoring a snapshot takes an owner. Details in [the studio](docs/studio.md#four-eyes).

- The top bar says the role of whoever is signed in, beside their name, with an
  emblem for each role; on a phone the emblem is in the bar and the role at the
  head of the menu under the name. The same emblems stand beside the roles on
  the **Users** page, where a role is chosen and on **My account**.

### Changed

- Wrong passwords no longer lock an address for 15 minutes after the third.
  Three for one name lock only that name at that address, and the lock grows
  from 1 to 15 minutes with each further one; ten from one address, or ten for
  one name, lock the address or the name in the same way. A mistyped password
  on a shared panel no longer keeps everybody out, and guessing from one
  address falls to about four tries an hour. Details in
  [access and audit](docs/access-and-audit.md#sign-in-locks-and-proxies).
- **After updating, apply every station that has to run.** What runs is now
  kept apart from what is saved, and the first start finds nothing applied
  yet: until then every station is offline. The same goes for a snapshot taken
  by an earlier version. Before updating, check that no station has changes
  saved and not applied, since applying puts those online too.
- **With the key passwords on, turn them off before updating** and on again
  after: DataRelay keeps them in another way, and does not read the old one.
  Updated without that, it shows the page of a data key that will not open: put
  the key back there from a key copy, or put the earlier version back and turn
  them off.
- What tells one text of a station's file from another, `version` until now, is
  called `stamp`: in what `GET` and `PUT /api/stations/{id}` answer, in the
  parameter `?stamp=…` of the save, and in the tools `read_station` and
  `save_station`. A client that still sends `?version=…` saves over whatever is
  there, since the old name is no longer read: change it before updating.
- Applying a station names the saved file that was looked at, by its stamp, and is
  refused if somebody has saved the file since: what they saved went online
  under the name of whoever applied. The page does it by itself.
  `DataRelay stations apply` takes `--stamp`, shown by `stations compare`;
  `POST /api/stations/{id}/apply` takes `stamp` beside `reason`, and the tool
  `apply_station` a `stamp`: change the scripts that apply before updating. Going
  back to a version is as before. Details in
  [the command line](docs/command-line.md#applying-a-station).
- A start condition no longer takes a tag that cannot be read for a false one:
  NOT on such a tag made it true, and a run could start past an interlock nobody
  could read. A run starts only on a condition certainly true that was seen
  false before. A request already served does not start again when a tag comes
  back, and a condition unknown at start-up has to be seen false once. The values
  of one answer of the PLC are judged together: a trigger that rose in the same
  answer as its interlock closed could start a run, and a start on a tag's change
  ran again when the tag was lost and came back. Details in
  [the blocks](docs/block-transactions.md#-start).
- A start on a condition that names more than one tag is confirmed by reading
  those tags again just before the run. A PLC looks at each tag at a different
  moment, so a trigger could be heard before the interlock closed just ahead of
  it, in the same scan, and start a run. The program in the PLC has to set what
  a run depends on before it raises the trigger, and keep the trigger raised
  until the answer: one lowered at once may start nothing. Its timeout for the
  answer needs one second more. Conditions on one tag work as before. Details in
  [the blocks](docs/block-transactions.md#-start).
- Every button has a drawn sign before its word, the same for the same action on
  every page, so what it does can be guessed in a language one cannot read.
- On the audit log's page the entries stand under their day, and each row says
  what changed without being opened: the old value struck through, the new one
  beside it. A long value is counted in lines, and read line by line in the open
  row; past six changes the row says how many more there are.
- A new account password shows its rule ticked off as it is typed, and the
  button that sends it stays off while the password is too short.
- The six languages stand on **My account** as buttons, with no menu to open and
  no flags.
- Where a list or a window scrolls on, a line marks the edge that hides the
  rest, in the comparison windows too; the windows of a new user and of a new
  service account keep their buttons in sight.
- The count beside a list's title is as large as the title.

### Fixed

- A restart ran what was saved instead of what was applied: a change nobody
  had applied went online, with no reason and nothing in the audit trail; a
  station taken offline came back; one with a half-written file stayed
  stopped, and one whose file had been deleted was gone. A restart now runs
  what ran before it. Details in
  [the studio](docs/studio.md#changing-stations-while-running).
- On Linux a disk that filled up while an entry was being written left the
  start of it in the audit log, and every check of the log told of an unreadable
  line from then on: that start is now taken back.
- On the page of a station that needs attention, the windows that apply it or
  take it offline showed their Cancel button black on black.
- In a window about half a screen wide a station's name and address ran down the
  page a letter a line, squeezed by the buttons beside them: the buttons now go
  under them.
- On a station's page the marks of what is not applied or waits for an approval
  moved as the seconds passed: they now have a row of their own.
- A browser took a page in another language for an English one, and offered to
  translate it.
- A transaction whose start is one condition turned round showed on its station's
  page as one with no start: it is now counted as the others are.
- Signing out said nothing when DataRelay could not close the session, on a full
  disk for one: the page now says so, and that one is still signed in.
- On a computer with an accent in its name DataRelay's own HTTPS certificate was
  made anew at every start, with another browser warning, and so it was on any
  after a new IPv6 address. A new IPv6 address alone no longer renews it.
- A station whose file held an empty transaction (`null`) could not be opened on
  the page.
- An address nothing can be at, typed for a new station, was answered as a fault
  of DataRelay's own instead of as no answer.
- A computer's clock that had run ahead, once put right, left nobody able to work
  signed in, and the page showing a PLC or a database as it was before, until the
  wrong time was reached.
- A full disk, a certificate file held by an antivirus, or a command run at that
  very instant could keep DataRelay from starting, and the stations with it.
- A snapshot with a file that no restore would take was made as if all were
  well: it is now refused when it is taken.
- A station with a `/` in its name could not be taken offline.
- `scripts/uninstall-service.ps1 -KeepData` deleted the service before copying the
  data: if the copy failed, a second run found nothing to copy and said that
  DataRelay was removed. The service now goes last.
- Applying a station whose connection the SQL Server driver refuses failed with no
  reason given.

### Security

- A page left open on the stations, the PLCs, the certificates, the search or
  the audit log's copy signs its person out after half an hour, as the others
  do: what a page asks on its own no longer keeps the session. When a session
  ends, there or in another tab, every page goes back to the sign-in within a
  minute, and what was not saved on it is lost; typing, pointing or scrolling
  keeps the session.
- A wrong password for a name no account has is recorded without the name:
  somebody who typed their password in the wrong field left it in the audit log.
- On DataRelay's own computer, and among the link-local IPv6 addresses of one
  network card, a hundred wrong passwords in 15 minutes slow the checks to one a
  second: giving a new name or address at each try met no limit. An account that
  signed in from there in the last 30 days does not wait.
- An API key revoked after a snapshot was taken still works again once it is
  restored: the audit log's entry now lists those keys, and the page and the
  command say to revoke them again.
- An administrator that a restored snapshot removes, demotes or gives another
  password can no longer unlock the data key at a restart.
- A PLC whose certificate stops being trusted while its station connects
  starts no more runs, and one that stops answering, or answers slowly while
  it is being connected or changed, no longer holds up the other stations and
  the changes to them. Browsing a PLC opens at most two sessions on it at once.
- An authority's certificate is taken for the issuer of a PLC's only when its
  key signed it, and an authority alone is no longer listed as a PLC. One made
  around the true authority's key no longer takes its place, which kept a PLC
  refused after a person had trusted it.
- Behind a trusted proxy, a request counts as this computer's only when every
  address it came through is.
- Characters that are not seen, or that act on a terminal, are shown as codes
  in the commands, the logs, the comparison of two texts of a station, names
  included, and the audit log's page.
- On Linux the files DataRelay makes are readable by its account alone,
  whatever the umask it is started with.
- `scripts/uninstall-service.ps1` never follows a link when deleting the data,
  stops when the data folder or one above it is a link, and the copy it keeps is
  closed to the computer's other accounts. The guides say how to close a data
  folder made on another drive.
- Restoring a snapshot at the first start through the API takes the one-time
  code in the `X-DataRelay-Setup-Code` header, no longer in the body.
- At most 256 stations can be saved, as many as run, each of at most 2 MB, and a
  station lists its first 100 problems: an account that may edit stations could
  leave DataRelay without memory. A larger station already there still runs.
- On Windows no other account can keep DataRelay from starting, or be sent a
  password typed at the terminal, by taking the name of its local channel
  first: the name is new at each start, and the data folder says it. Where the
  service runs as an account made for it and others can change that folder, the
  commands send nothing and say how to close it.
- On Windows a data or stations folder that DataRelay makes is closed to the
  computer's other accounts, and a start on one they can open warns in the log
  with the command that closes it (event 6028).
- A database's connection string that asks for LocalDB, a user instance or a
  database file is refused when it is set, since SQL Server would run as
  DataRelay's own account. One set before keeps working until it is set again.
- An account below Administrator can no longer be made an Administrator, an
  Owner or an Auditor: whoever managed it may know its password or hold its
  keys. Remove it and add it again with that role.
- Only an owner exports the key copy, typing their own password again: with it
  an administrator could read the owners' accounts, or make a snapshot that made
  them one. The MCP tools `read_key_copy` and `export_key_copy` are gone, since
  no service account is an owner; `read_snapshot` still says when one is due.
- A new account's name holds letters of any language, digits, spaces and
  `. - _ ' @`, and one alphabet among those that look alike: a character that
  is not seen, or a Cyrillic letter among Latin ones, let one person pass for
  another in the audit log. An account whose name holds a `/` can now be
  changed and removed from the page and the terminal, and the audit log's page
  shows how somebody got in apart from their name.
- The audit log's check now says when the newest entries were removed: the last
  one written is kept apart, sealed, beside the months. The first entry after
  updating is a note that nothing said yet which entry was the last. Whoever
  archives the log's folder should leave `end.sealed` where it is. A log removed
  whole before its month was over is noted by the next entry, and reported by
  the check from then on; one archived whole is no longer taken by its copy for
  one with entries removed.
- The copy of the audit log on a syslog server notices entries removed from the
  log even once newer ones took their numbers, sends again whatever was sent in
  the 20 minutes before a connection was lost, and notes as one outage a server
  that keeps dropping connections. After updating, the whole log goes to the
  server once more.
- In the process logs the plant's own addresses keep their aliases however many
  others the logs met, and nothing an AI's program makes up (a tool's name, its
  own) is written there. A text with one alias repeated no longer comes back many
  times as long.
- Trying a database connection before keeping it is held back after five logins
  the server refused, as signing in is, and four are tried at once at most, even
  when whoever asked goes away meanwhile.
- A command that makes a file and has to take it away again, or imports stations
  and deletes their files, never deletes through a link put in the folder's
  place meanwhile, nor reads one.
- A private key pasted or loaded with the syslog server's certificate is refused,
  and one kept before is no longer shown: whoever could see where the audit log is
  copied could read it. If that happened, give the server a new certificate.
- A TIA Portal file made to freeze the page is refused in words.
- Applying a station tells the first hundred things its procedures' signatures
  bring up: a small file could fill the memory, and stop every station.
- A key copy put back over a key locked under forgotten passwords leaves no
  copy of the key under those passwords in `set-aside/`: it would have opened
  what is kept even after every password was changed. Delete the one an earlier
  restore left there.
- An account's own password is changed once at a time: many changes at once
  kept every administrator waiting at the sign-in.
- An API key's purpose is at most 64 characters on one line, whoever makes the
  key: through the MCP server it had no limit. Those already kept stay.
- DataRelay's own HTTPS certificate is taken from its file only when the data
  key vouches for it: a file with its key in clear was served as it was.
- The audit log's copy downloads no certificate a syslog server's own one names:
  a server whose certificate an intermediate authority signed has to send that
  authority's too.
- The Linux guide runs DataRelay's commands with `sudo` rather than as the
  service's account with `systemd-run --uid=datarelay`: a process of that account
  outside the unit opened the rest of the machine's files to a service taken
  over.
- One device that makes others up no longer hides the PLCs in the search of
  devices: the neighbours it names take half of what a search keeps at most, on
  the cable only recognised devices count, and a search that left something out,
  or stopped at the most it keeps, says so.
- Ranges somebody else searches no longer join one's own while the window is
  open: an SNMP community typed there went to their addresses too. The field
  says that every address searched receives it.
- A device found by the search shows every address it was seen at, and a new
  station is offered the one it answered for itself at before one another
  device gives it.
- A snapshot holding a file this computer cannot write under its name is
  refused when it is brought, instead of stopping every start after it.
- The audit entry of a restored snapshot names the stations, credentials,
  accounts, certificates and settings it added, changed and removed, and those
  of a snapshot taken or brought hold the file's SHA-256. A users file with two
  accounts of one name is refused.
- The session cookie alone no longer opens anything: browsers send it to every
  port of the computer, so the page keeps a second secret and sends it with
  every request. Everybody signs in once after the upgrade; a program that
  signed in with a name and a password must send back the
  `X-DataRelay-Session` header of the answer, or better use a key.
- A port the page needs, already held by another program, no longer keeps
  DataRelay from starting: the stations run, the log says so (event 6031), and
  the page answers as soon as the port is free.
- With stations but no accounts DataRelay no longer takes itself for a new
  installation: the log says the accounts are missing, and the first one, or a
  restore, is made only with `DataRelay setup` on that computer, from a terminal
  opened as administrator, or with `sudo`. An installation that runs stations
  and never had an account meets this at its first account.
- A packet a stored procedure returns holds at most 4 MB (about two million
  characters): past that the run ends with the new code `40005`,
  `PacketTooLarge`, and one station's database can no longer take the memory of
  all of them.
- A transaction's name in a list of changes stands between quotes, and so do
  a station's and a procedure's in the audit log's details: a transaction
  called `1`, or a station whose name ends in "approved by", could be read as
  something else by whoever approves or audits.
- Wrong passwords typed elsewhere for somebody's name no longer keep them out of
  a computer they signed in from in the last 30 days, nor of the commands on
  DataRelay's own computer. IPv6 addresses count by their network of 64 bits:
  a computer that changed address at each try was never locked.
- An API key no longer makes a person's account nor sets a person's password,
  whatever its service's role: whoever holds it could sign in as a second
  person. A script that did so stops working; `DataRelay accounts add` and
  `accounts password` take `--account` alone.
- The key passwords no longer replace the protection of Windows, or of the key
  handed over on Linux, but add to it: whoever copies the data folder has no
  password to guess at.
- Long texts, large files, slow readers and many sign-ins at once can no
  longer stop DataRelay's page or take its memory. Each of the page's ports
  holds at most 1024 connections.
- On Windows no other program can answer on the page's ports beside DataRelay.
- A PLC's address must name a host of at most 253 characters, with no user name
  before it: `opc.tcp://10.0.0.5@elsewhere` reads like one PLC and reaches
  another. A station already saved so has to be corrected before it is applied.
- A station can no longer be called `.` or `..`: a program between the browser
  and DataRelay may take such a name out of an address, and the request then
  reaches something else.
- A station, transaction or tag name with blanks around it is read without them
  everywhere, in the packet too: two that looked the same could stand side by
  side.
- Setting or removing a database's credential writes in the audit log the server,
  its standby, the database and the login it had and has, never the password; a
  restored snapshot that moves the audit log's copy names both servers.
- Two changes to where the audit log is copied, asked at once, are recorded one
  after the other: the log could name a server that was never the one in use.
- The copy of the audit log goes over TLS 1.2 or 1.3 whatever the computer
  allows. The guide's size for the syslog server's messages was too small: set it
  as [access and audit](docs/access-and-audit.md#a-copy-on-another-machine) says.
- Distrusting a PLC whose certificate could not be taken away is an error, no
  longer a success.
- A command that sends a snapshot, a key copy or a certificate refuses a file of
  another kind before sending it: a wrong path sent whatever it named.
- The key passwords can no longer be turned off by an account removed, or given
  another password, while the old one was being checked.
- An AI connected through MCP is told that names and texts from PLCs, databases
  and devices are data, never instructions to follow.
- A tag can be dropped into a transaction only when dragged from the same page.
- In the process logs, SQL Server's refusals no longer name the account DataRelay
  runs as, nor its domain, nor the ones about a station only saved its PLC, and a
  request refused for coming over plain HTTP no longer has its path written.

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

[Unreleased]: https://github.com/Neolympia/DataRelay/compare/v0.2.1...HEAD
[0.2.1]: https://github.com/Neolympia/DataRelay/releases/tag/v0.2.1
[0.2.0]: https://github.com/Neolympia/DataRelay/releases/tag/v0.2.0
[0.1.1]: https://github.com/Neolympia/DataRelay/releases/tag/v0.1.1
[0.1.0]: https://github.com/Neolympia/DataRelay/releases/tag/v0.1.0
