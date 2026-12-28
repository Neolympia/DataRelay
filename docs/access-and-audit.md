# Accounts, access and the audit trail

Who may sign in and do what, and the record of everything they did.

## Accounts

Signing in needs an account. At the first installation there is none: the page
asks to create the first, an owner. From the PC DataRelay runs on that is
enough; from another computer it also takes the one-time code DataRelay writes
in the log at startup, so nobody on the network can get there first. An installation that has stations
but no accounts is not a new one: somebody took the accounts' file away, or the
data folder came back without it. The log says so (event 6030), no code is
written, and the page makes no account, on that PC either: only `DataRelay setup`,
from a terminal opened as administrator (on Linux, with `sudo`), makes the first
one, and `DataRelay setup restore` brings back a snapshot. Accounts
are kept encrypted with the data key in the data folder (`DATARELAY_DATA`),
apart from the stations, and only a PBKDF2 hash of each password is kept. The
sign-in locks, the closed sessions and the audit log copy's target and progress
are encrypted the same way. Every API needs a session, or a service account's
key, and refuses what the account's role and permissions do not allow. Signing
out ends the session on the server too: a copy of its cookie no longer works.
A browser sends a cookie to every port of a computer, so the cookie alone opens
nothing: the page keeps a second secret of the session, which only pages served
from DataRelay's own address and port can read, and sends it with every request.
A session nobody uses ends after 30 minutes, and any after 12 hours. The page
then clears itself within a minute, and at once when its person signs out in
another tab: what was typed and not saved goes with it. Typing, pointing or
scrolling counts as use.

## Roles and permissions

An account has one role. Six of them are a ladder, each with every power of
those below it:

| Role | What it adds |
| --- | --- |
| Observer | Sees the state and the stations' configuration |
| Operator | Has a station that waits for its PLC try again now |
| Maintenance technician (`Maintainer`) | Trusts, distrusts and discards the PLCs' certificates; takes snapshots |
| Integrator | Creates, edits, applies, takes offline and deletes stations; approves what somebody else saved, with [four eyes](studio.md#four-eyes) on; searches for devices; sets the databases' credentials |
| Administrator | Manages the accounts below their own; restores snapshots; turns the key passwords on or off; reads the audit log; resolves log aliases |
| Owner | Manages administrators, auditors and the other owners; makes the key copy, with their own password typed again; decides where the audit log is copied and whether four eyes are on |

The **Auditor** stands apart from the ladder: they read the audit log, see
where it is copied and resolve log aliases, and see nothing of the plant.

A **permission** gives one account a single power more than its role holds:

| Permission | `--grant` | Given from |
| --- | --- | --- |
| Take snapshots | `TakeSnapshots` | Operator |
| Manage PLC certificates | `ManageCertificates` | Operator |
| Translate logs | `TranslateLogs` | Observer |
| Approve stations | `ApproveStations` | Observer |

An auditor takes none.

Powers go only downwards, whichever way the change is asked for (the page, the
terminal, the API or an AI):

- whoever manages accounts reaches only those whose role is below their own,
  never a peer's nor their own, and gives only roles below their own;
- an account below Administrator never becomes an Administrator, an Owner or an
  Auditor: whoever managed it may know its password or hold its keys, so it is
  removed and added again with that role;
- owners are the exception: they name one another, set one another's password
  and remove one another, but never themselves, so there is always an owner;
- only owners manage auditors, so the people the audit log checks do not
  choose who reads it, and only owners decide where it is copied;
- only owners turn [four eyes](studio.md#four-eyes) on or off;
- with four eyes on, only an owner restores a snapshot;
- a snapshot an administrator restores leaves every account not below their
  own, where the audit log is copied and four eyes
  [as they are now](windows-service.md#restoring-it-on-this-computer).

A new account's name holds letters of any language, digits, spaces and
`. - _ ' @`, at most 64 in all: nothing that is not seen, nor letters of two
alphabets that look alike (such as Latin, Greek and Cyrillic), since the audit
trail and the approvals name people by it alone. An account that already has another name
keeps it.

A **service account** is for a system: it has API keys instead of a password,
and a role like anybody's, at most Administrator, or Auditor. Only an owner can
make one with either of those two. Its keys never make a person's account nor
set a person's password, whatever its role.

Changing an account's role, permissions or password ends its sessions at once.

## A forgotten password

Whoever manages an account sets a new password for it, on the **Users** page
or with `DataRelay accounts password <name>`: an administrator, or an owner.
An owner's is set by another owner.

When no owner can sign in, an administrator of the computer DataRelay runs on
sets the owner's password from a terminal there, opened as administrator, with
`DATARELAY_DATA` set to DataRelay's data folder:

```bash
DataRelay accounts recover <name>
```

The new password is asked twice, without echo. The command works only on the
[local channel](command-line.md), never from the page or the network, and only
for an owner that exists: a wrong name is refused with the owners' names. The
owner's sessions are closed and the wrong passwords typed for that name on this
computer are forgotten; a computer on the network that was locked waits until
its lock runs out. With the [key passwords](windows-service.md#key-passwords)
on, the new password unlocks the data key too. If the data key is still locked,
unlock it or put it back from a key copy first.

This gives an administrator of the computer nothing they could not already
take, since they control the data folder, but it leaves a trace: the audit
trail records it as an action of its own, with the system's account that did
it, and the process logs hold a warning (event 6203). If the owner has left,
recover their account, name another owner with it, and let that one remove the
old account.

## Sign-in locks and proxies

Three wrong passwords for one name from the same address lock that name at
that address: a colleague at the same panel, and the same person at another
computer, still sign in. Two higher limits catch whoever tries many names, or
uses many computers: ten wrong passwords from one address, for any names, lock
the address, and ten for one name, from any addresses, lock the name.

The lock of the name does not hold where that account signed in from in the
last 30 days, nor in the commands run on DataRelay's own computer: whoever
keeps typing wrong passwords for an administrator does not keep them out of the
computers they use. The other two locks hold there too. IPv6 addresses count by
their network (`/64`), since one computer can take any of its addresses: on an
IPv6 network ten wrong passwords lock the whole of it.

The first lock lasts a minute, and each further wrong password brings a longer
one: 2, 4, 8, then always 15 minutes. One wrong password is forgotten for every
15 minutes without a lock. Signing in clears the wrong passwords counted for
that name at that address, and from a place the account had not used lately
those of the name too, never those of the address. Fast
or slow, whoever keeps guessing gets about four tries an hour from one address,
and about four an hour for one name.

The locks survive restarts, and passwords sent all at once are held to the
same number as one after the other. On the computer DataRelay runs on, where
every account arrives from the same loopback address, the address has no limit
of its own, so one local user's mistakes do not lock the others out. There, and
among the link-local addresses (`fe80::`) of one network card, a hundred wrong
passwords in 15 minutes slow the checks to one a second instead: signing in may
then take a while, except where the account signed in from in the last 30 days.

When DataRelay sits behind a reverse proxy (nginx, IIS…), the browser's real
address arrives in the `X-Forwarded-For` header, which anyone can write:
DataRelay believes it only when the request comes from a proxy listed in
`DATARELAY_TRUSTED_PROXIES` (addresses or networks, for example
`127.0.0.1, 10.0.5.0/24`). Without a list the header is ignored, and if it
arrives anyway DataRelay writes so in the log; a value written wrong stops
the startup.

## The audit trail

Every change to stations and accounts, every sign-in, every wrong password (not
the name typed, when no account has it: it may be a password in the wrong field)
and every time the Log aliases page or `DataRelay aliases` tells an alias back goes
into the **audit trail**, in `audit/` in the data folder: who, when, from where,
what changed field by field and, to apply a station or take it offline, why.
An approval, and turning four eyes on or off, have entries of their own. The
entry is written before the change, and if the audit trail cannot be written the
change is refused. Only what brings the data key itself back (unlocking it,
putting it back from a copy, starting over, a restore at the first start) is
written right after it is done, since the log is sealed under that key.

Each line is encrypted with the data key, so without it a line can be neither
read nor altered. Every entry also carries the SHA-256 hash of the one before,
so a line damaged, edited or removed from the middle shows up in `GET
/api/audit/verify` or `DataRelay audit verify`, and every entry read with `GET
/api/audit` says whether it is still the one written. The last entry written
is also kept apart, sealed, in `end.sealed` beside the months: with the newest
lines cut off, the check says entries are missing, and the next entry leaves a
gap in the chain instead of taking their numbers. If that file is gone, the
log notes it. If every month is gone while the last was not over, the next
entry is preceded by a note that says so, and the check reports it. It does not protect against someone who can use the data key
(the service's account, or an administrator of the computer) and recompute the
hashes: only a copy kept on another machine, described below, catches that, or
the whole folder put back as it was before. DataRelay never deletes anything:
there is one file per month, and archiving the old ones is up to whoever
manages the machine. The auditor, the administrators and the owners read the
audit trail: on the studio's Audit log page, which checks the whole chain as
it opens and marks in red every entry changed after it was written, with
`DataRelay audit list`, or with `GET /api/audit`.

## A copy on another machine

An owner can have every entry **copied to a syslog server** on another
machine, on the studio's Audit log copy page or with `DataRelay audit-copy
set`. The copy goes over TLS only (RFC 5425, port 6514 by default), checking
the server's certificate and its name against the machine's authorities or a
certificate given on the page: the authority that signed the server's, or the
server's own if it is self-signed. The server has to send any intermediate
certificate between its own and that authority's: DataRelay downloads none.
Each entry is one RFC 5424 message, facility `log audit` (code 13), whose text
is the line exactly as it stands in the file and whose message id is its
sequence number, so the copy can be compared with the original. Most entries
take under a few kilobytes, but one that creates, saves, applies or deletes a
station holds every value it changed, before and after: several megabytes for
a station near the 2 MB it may have. Set the server's maximum message size to
16 MB, or to several times the largest station's file: rsyslog's default of 8 KB
cuts or splits even a small station's, and what arrives cut can no longer be
compared with the original. When a copy is first set up, the whole log goes, at up
to about 2000 lines a second. If the server cannot be reached nothing stops:
changes go on being recorded, the entries are sent when it returns, the page
warns the auditor, the administrators and the owners, and after a minute the
log itself notes the interruption. Until they arrive, those entries are as
exposed as the local file. Syslog over TLS has no acknowledgement, so the page
says up to which entry was sent, and an entry is taken for arrived only once
its connection has stayed open for 20 minutes more: after a lost connection,
or a restart, the ones sent since go again, and after a loss the 500 before
them too. An open connection is all DataRelay can go by: whoever controls the
network between the two can keep one open and throw away what goes through it,
unseen by DataRelay. The server sees it as a gap in the sequence numbers, so
have it raise an alarm on gaps, and when no entry has come for longer than is
usual for the plant. A repeated entry is told apart by its sequence number. An outage is
over once a connection has held for a minute: a server that takes connections
and drops them is one outage, noted once. If the newest entry sent is no
longer in the log, because its newest lines or files are gone or an old backup
was restored, the log notes it and goes to the server again as it now stands;
the server then holds the same sequence numbers twice, perhaps with different
text. DataRelay does not authenticate itself to the server (no client
certificate).
