# Running DataRelay as a Windows service

How to install DataRelay on a Windows PC or server so that it starts with the
machine, runs under an account of its own and stops cleanly. Every command
below runs in a PowerShell opened as administrator.

When the Windows service manager starts it, DataRelay tells the manager that
it is running and when it has stopped. Since a service has no console, its
log goes to the Windows event log: at startup the whole report, then the
warnings and errors. Started from a console, it logs to the console.

## 1. Install it

1. Install the
   [ASP.NET Core Runtime 11](https://dotnet.microsoft.com/download/dotnet/11.0)
   (x64). The program does not bring it along, so that it can be updated
   without waiting for a release of DataRelay.
2. Download `DataRelay-X.Y.Z-win-x64.zip` from the
   [latest release](https://github.com/Neolympia/DataRelay/releases/latest),
   [check it](getting-started.md#checking-a-download) and extract it.
3. In the extracted folder:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install-service.ps1
   ```

   `-ExecutionPolicy Bypass` is for this one command: Windows otherwise
   refuses a script that comes from the Internet.

The script says what it will do and asks before it starts. It changes nothing
when the runtime is missing. Then it:

- puts the program in `C:\Program Files\DataRelay`, which only
  administrators can change: the service cannot replace its own program, and
  neither can anyone who takes it over;
- registers the source `DataRelay` in the Application event log, without
  which the service would log nothing;
- creates the service under `NT SERVICE\DataRelay`, a virtual account:
  Windows creates it for this service alone, with no password to manage and no
  rights beyond those it is given;
- has it start about two minutes after the other automatic services, when the
  machine has finished starting;
- has it start again 10 seconds after a crash, twice, then every minute, also
  when DataRelay stops on its own with an error code: a restore at the first
  start needs this, since DataRelay then stops with exit code 3 so that the
  next start puts the restore in place;
- starts it, and shows what it logged.

To install a program [built from the source](getting-started.md#building-from-the-source),
publish it, which also builds the page and so needs Node.js, and name its
folder:

```powershell
dotnet publish src/DataRelay.WebStudio -c Release -r win-x64 -o publish
powershell -ExecutionPolicy Bypass -File scripts\install-service.ps1 -Program publish
```

## 2. Create the first account

```powershell
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'DataRelay' } -MaxEvents 10 | Format-List TimeCreated, Message
```

The log at startup says how many stations are ready and which were left out
and why. On a fresh installation it also gives the one-time code to create the
first account from another computer; on this machine, open
<http://localhost:5100> (or the port in `DATARELAY_PORT`) and no code is
needed. Choose **New installation** to create the first account, or
**Restore a snapshot** to bring back the installation this computer
replaces ([From a snapshot and its key copy](#from-a-snapshot-and-its-key-copy)).
On this machine the first account can also choose to be asked for a password
at every restart ([Key passwords](#key-passwords)).
When the studio listens on the network, the log gives the SHA-256
fingerprint to compare with the one the browser shows.

Once the data key opens, the event log names no station, transaction, PLC, SQL
server, database, login, procedure, client address or syslog server: each
appears as an alias such as `alias-3f9a2c1e`, the same for the same value while
the key stays the same. To read the values back, write the lines into a file and
run `DataRelay aliases` on it in a terminal opened as administrator, with
`DATARELAY_DATA` set to the service's data folder: the running service tells
each alias back with its own dictionary, over its local channel, once an account
that [may resolve them](command-line.md#log-aliases) has signed in. The same can
be done by pasting the lines on the studio's **Log aliases** page, under
**Audit**. Either way the audit log records which aliases were resolved, never
their values. While the service is stopped, no alias can be resolved.

```powershell
$env:DATARELAY_DATA = 'C:\Windows\ServiceProfiles\DataRelay\AppData\Local\DataRelay'
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'DataRelay' } -MaxEvents 200 |
  ForEach-Object Message | Set-Content -Encoding utf8 datarelay.log
& 'C:\Program Files\DataRelay\DataRelay.exe' aliases datarelay.log --account auditor
```

What is logged before the key opens stays as it was written, and so does a name
DataRelay has not met yet. While the data key will not open, logs stay in the
clear and no alias can be resolved, but no name of the plant can be read
either: every one is kept under that key.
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
starts. The reason is in the event log as an error, event 6008, "DataRelay did
not start: …", and DataRelay stops with exit code 2. In the System log Windows
records that the service ended with an error (event 7023) and when it will
start it again (event 7031). Event 7023 names the
exit code with Windows' own text for that number, which does not apply here:
2 reads "The system cannot find the file specified", and 3, after a restore
at the first start, "The system cannot find the path specified". The reason
is the one in event 6008.

## 3. Settings

The [variables](running.md#variables) are given to the service in the
`Environment` value of its registry key, one `NAME=value` per line:

```powershell
New-ItemProperty -Path HKLM:\SYSTEM\CurrentControlSet\Services\DataRelay -Name Environment -PropertyType MultiString -Force -Value @(
    'DATARELAY_LISTEN=5443'
)
```

They are read when the service starts: `Restart-Service DataRelay` after a change.

If another program on the machine already uses port 5100, add
`DATARELAY_PORT=5110` (any free port number) and open the studio at that port.

**Every local user can read this key.** Put no password in it: connect to SQL
Server with Windows authentication (below), which needs none, or set the
connection string under **Databases**, on the Stations page (below).

For the engine without the web studio, for a site whose IT allows no listening
port, end the service's program path with `--no-web` and restart it; an update
keeps it:

```powershell
Get-CimInstance Win32_Service -Filter "Name='DataRelay'" |
  Invoke-CimMethod -MethodName Change -Arguments @{ PathName = '"C:\Program Files\DataRelay\DataRelay.exe" --no-web' }
Restart-Service DataRelay
```

`ReturnValue` is 0 when Windows took the change.

## Where the data is

With the virtual account, the data folder is
`C:\Windows\ServiceProfiles\DataRelay\AppData\Local\DataRelay`: the stations
(`stations\`), the accounts, the audit log, the keys and the certificates.
Only the service and administrators can open it. Encrypt the disk (BitLocker)
against a stolen machine or disk.

**A copy of the folder alone does not move DataRelay to another computer.** What
is encrypted in it opens only for this service's account on this machine. Together
with the [key copy](#the-key-copy), which holds the key, it moves everything,
audit log included: see
[Moving to a new computer](#moving-to-a-new-computer). Keep copies of the folder
as safely as the machine, since the audit log in it records who did what.

`DATARELAY_CONFIG` and `DATARELAY_DATA` move the stations and the rest of the
data elsewhere, each to a folder the service's account can write to. A folder
that does not exist is made at the start, closed to everybody but the service,
the administrators and the system. One made by hand on a data drive can usually
be changed by every account of the computer: close it before the first start.

```powershell
New-Item -ItemType Directory D:\DataRelay | Out-Null
icacls D:\DataRelay /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" "NT SERVICE\DataRelay:(OI)(CI)M"
```

A start on a folder other accounts can open goes on, and warns in the log
(event 6028) with who they are and the command that closes it. If the service
runs as an account made for it, rather than the virtual one, the terminal's
commands send nothing while others can change that folder: they could have put a
program of their own in DataRelay's place, to read the password. The refusal
says how to close it.

Without
`DATARELAY_CONFIG`, `stations\` stays inside the data folder, wherever
`DATARELAY_DATA` puts it. The OPC UA certificates (`protocols\opcUa\`) are
always inside the data folder.

The keys that sign the studio's sessions (`keys\`) are encrypted with the
data key described below, and the private keys of the certificates DataRelay
makes for itself are kept under passwords drawn from it: the studio's HTTPS
certificate (`https\certificate.pfx`) and the OPC UA client's
(`protocols\opcUa\private\`). A copy of the folder does not carry a usable key. Under a
new data key, after starting over, those keys cannot be opened and DataRelay
makes new ones; the old OPC UA keys are moved to
`protocols\opcUa\set-aside\<date and time>` and never deleted. Then:

- whoever was signed in signs in again;
- the browser warns about the new HTTPS certificate, whose fingerprint is in
  the log;
- the log warns (event 2003) that the OPC UA certificate is new, and every
  PLC has to trust it before DataRelay can connect to it again.

A certificate given with `DATARELAY_HTTPS_CERT` is left as it is: its own
password protects it. Putting the key back from a key copy spares the PLCs
the new certificate.

Stations, the databases' credentials, the accounts and the
settings are encrypted with one key, `secrets\data.key`. It too is encrypted for
the service's account, but DataRelay never replaces it on its own: the fault may be
temporary, and a new key would lose everything kept under the old one. While the
key will not open, nothing can be read: no station runs, and nobody can sign
in. The log reports it (event
6010), and the studio shows only a page that says so, on this machine
(<http://localhost:5100> unless `DATARELAY_PORT` says otherwise), not on the
network unless `DATARELAY_KEY_PAGES_ON_NETWORK` is `true`
([running.md](running.md)).

When the file exists but the service's account cannot read it (its permission was
removed, another program has it locked, or its drive is offline), the key is out
of reach, not lost. The log then reports event 6016 instead of 6010, with the
key's path and the account name, and the studio page says the same. Restore the
account's read access (or bring the drive back online), then restart the
service. Nothing is lost.

Bring the key back first if you can: the service's account, or the computer's
profile, as it was. Restart the service once it opens.

If that is not possible, the page asks for the code that DataRelay writes to
`start-over-code.txt` in its data folder; it writes a new one at every start
that finds the key unreadable. Only someone who can read that folder has it: by
default the service's account and the computer's administrators, unless
`DATARELAY_DATA` moves the data to a folder with other permissions.

With a [key copy](#the-key-copy), **put the key back**: enter the code, choose
the copy's file (`.drkey`) and type its password. The copy's key goes in only
if it opens what is kept in the data folder. A copy of another installation,
or one made before a start over (which made a new key), is refused and changes
nothing. The key that would not open goes to `set-aside\<date and time>` in the
data folder. Restart the service. Stations, credentials and accounts then open
as before, and so do the audit log and the certificates in the folder. The
audit log records who put the key back.

Without a copy, **start over** on that page with the same code. Whoever starts
over creates the first account. Everything kept under the key, and the key,
then go to `set-aside\<date and time>` in the data
folder, with `where-from.txt` saying where each folder came from. They stay there
90 days in case the key comes back, and a start after that deletes them (event
6015). Restart the service: it starts as a new installation. Create the first
account; a snapshot taken before does not open under the new key. The audit
log is encrypted with the key too, but it is not set aside with the rest: its
monthly files move to `audit\before-<date and time>`. DataRelay never deletes that
folder, and the old key, taken from a key copy, still opens it. A new log
starts, its first entry recording who started over.

Both are also done from a terminal opened as administrator on this machine,
with `DATARELAY_DATA` set to the service's data folder: `DataRelay key-copy
restore <file.drkey>` asks for the copy's password without echo, and
`DataRelay start-over` asks nothing. They reach the running service over its
local channel, so the service itself puts the key in place, under its own
account, and no code is asked: the channel opens only to the service's account
and the administrators, who can read it. With `--no-web`, a data key that will
not open leaves DataRelay waiting on that channel, with no station running,
since none can be read, and these
commands are the way out. Restart the service afterwards.

Under the service, stations come from the page, or from JSON files with
`DataRelay stations import <file | folder>` in an administrator's terminal on
this machine, with `DATARELAY_DATA` set to the service's data folder: the
command reaches the running service over its local channel, so the service
keeps them under its own key. It signs in with a DataRelay account allowed to
edit the configuration, and deletes each file once kept.

## The snapshot

A snapshot is a file holding the data folder as it stands: the stations, with
who saved and approved their files, whether [four eyes](studio.md#four-eyes) are
on, the credentials of the databases, the accounts with their password hashes
and API key hashes, where the audit log is copied to, DataRelay's own HTTPS
certificate, and the OPC UA certificates under `protocols\opcUa`: its own, with
their keys, and the PLCs' it trusts. The files go in as they are on disk, so
what was encrypted stays encrypted, and the whole is sealed again with the data
key.

The data key itself never goes in. A snapshot therefore opens only where that
key does: on the computer that took it, or on one where the key was put back
from a key copy. Whoever finds the file alone holds nothing readable.

It does not hold the audit log nor the stations' versions, which a restore would
take back in time; the sessions and sign-in lockouts, which a restore would
reopen or lift; a certificate given with `DATARELAY_HTTPS_CERT`.

A maintenance technician and every role above can take one, and so can an
operator given the [permission](access-and-audit.md#roles-and-permissions).
Restoring one replaces accounts and credentials, so it takes an administrator or
an owner, and with [four eyes](studio.md#four-eyes) on an owner. A snapshot with no owner's account in it is refused. Roles are kept by
name: a users file or a snapshot that names a role this version does not know
does not open.

### Taking it

In the studio, open **Backup** and choose **Take a snapshot**. A password is
optional: leave both fields empty for none. With one, which follows the same
rules as the key copy's below, the file needs the password as well as the key,
so a file that leaves the plant stays closed to whoever later finds the key
too. The browser downloads `DataRelay-<COMPUTER>-<yyyy-MM-dd>.drsnapshot`.
DataRelay does not store the file or the password; the audit log records who
took it, the names of its stations and credentials and how many accounts it
holds, with the file's SHA-256, never a value.

When another program holds a file open, a backup agent or an antivirus,
DataRelay retries for about three seconds. If the file is still held, or
DataRelay may not read it, no snapshot is made and the page names the file: a
snapshot missing that file would delete it at a restore.

The page asks for a new snapshot when none was taken here, and whenever a file
it would hold has changed since the last one. The **Backup** page also says
when a key copy is due.

### Restoring it on this computer

Open **Backup**, choose **Restore a snapshot**, pick the file, type its
password if it has one, and confirm. A wrong password, a file taken under
another data key, another file, or a snapshot holding a file this computer
cannot write under its name is refused and nothing changes. The page then
shows what the file holds, and a request to restart appears on every page for
anyone who can take snapshots. Until then nothing changes, and **Discard it**,
for whoever can restore one, takes the file away.

```powershell
Restart-Service DataRelay
```

At that start, before anything reads the data folder, the snapshot replaces
what it holds: whatever it does not hold is deleted, and the stations start on
what it held. Restored by an administrator, it leaves as they are now the
accounts of owners, administrators and auditors, where the audit log is copied
to and whether four eyes are on: a restore is no way around [who manages
whom](access-and-audit.md#roles-and-permissions). Restored by an owner, it
replaces them too.

**API keys and passwords come back as they were.** A key revoked since the
snapshot was taken works again, and a password changed since is the old one:
after the restart, revoke that key and change that password again. The audit
log's entry of the restore lists every key that did not work before it and does
now.

The audit log records who asked, what came in and, by name,
which stations, credentials, accounts, certificates and settings it added,
changed or removed; the entry of the snapshot brought holds the file's
SHA-256, the same as when it was taken unless somebody altered it. The log
says so (event 6012). Every session open before it ends: whoever was signed in
signs in again. If the snapshot cannot be put in place, DataRelay stops with
the reason (event 6008) rather than run on a mix of old and new, and does it
all again at the next start. A snapshot waiting that no longer opens is
reported (event 6013) and leaves the data folder as it is; one an
administrator brought before four eyes were turned on is discarded, with an
entry in the audit log (event 6029).

**Any later restart applies it too**, even a blackout weeks later: restart when
you upload, or discard it.

## The key copy

The key copy is a file holding only the data key, which encrypts the stations,
credentials and accounts. It is encrypted with a password of your own. It holds
no certificates: those travel in the snapshot or in a copy of the data folder.
Whoever has only a snapshot, or only the key copy, has nothing; keep them
apart. Only owners can export one, since whoever opens it can read every
account and seal a snapshot of their own making.

While the key opens, a key copy cannot be imported anywhere: the key in use
already opens everything. The key goes back only on the page shown while the
key will not open, [above](#where-the-data-is), which is also how a copy of the
data folder opens on a [new computer](#moving-to-a-new-computer).

### Making it

In the studio, open **Backup** and choose **Export the key copy**. The file's password is typed twice, and your
own once: a session left open is not enough. The file's password must have:

- 15 to 128 characters, spaces allowed;
- an uppercase letter, a lowercase letter, a digit and a character that is
  neither, such as a space or a sign;
- no more than 3 equal characters in a row;
- none of the most common passwords, and no `DataRelay`, account name or
  computer name anywhere inside it, in any letter case.

Words are allowed: a sentence is easier to keep than a jumble. The browser
downloads `DataRelay-<COMPUTER>-<yyyy-MM-dd>.drkey`. The file is encrypted with
AES-256-GCM under a key derived from the password with PBKDF2-SHA256 and
600,000 iterations. DataRelay does not store the file or the password; the
audit log records who made it, never the password.

The page says when a new key copy is due: none was made on this computer, or
the data key changed since (after starting over).

### Keeping it

DataRelay does not keep the password. Without it the copy cannot be opened.

- Keep the file away from the computer, with the plant's other backups.
- Keep the password apart from the file: in the plant's password manager, or
  written down in a sealed envelope in a safe. Never in the same folder, mail
  or drive as the file.
- Keep the key copy apart from the snapshots and from copies of the data
  folder: with both, someone can open what they hold.
- Try the copy before it is needed: copy the data folder to a spare computer
  and put the key back there, as for [moving](#moving-to-a-new-computer).

### Putting it back

Only on the page DataRelay serves on this computer while the data key will not
open, as described in [Where the data is](#where-the-data-is): enter the code
from `start-over-code.txt` in the data folder, choose the `.drkey` file, type
its password and choose **Restore the key**. Then restart the service.

## Key passwords

By default Windows opens the data key when the service starts, so DataRelay
starts by itself after a power cut. A stolen disk is then protected as far as
the machine's own protection reaches (BitLocker, the service account). For more,
the data key can be kept under the administrators' passwords instead: after
every restart nothing runs, no station and no sign-in, until an administrator
types their password on this computer. In this section an administrator is
anyone with the Administrator or the Owner role. Make sure, with whoever
programs the PLCs, that the plant can run without DataRelay until an
administrator arrives.

### Turning it on and off

On the first start, on this machine, choose **Ask an administrator's password
at every restart** while creating the first account. Later, an administrator
turns it on or off from **Backup**, section **Key passwords**, on this
machine only and with their own password typed again.
The audit log records each change. Turning it off puts the key back under
Windows' protection.

### Who can unlock

Each administrator has a slot of their own: the data key under their account's
password. The slots stay under Windows' protection too, so a copy of the data
folder gives nobody a password to try: on another computer the key goes back
from a [key copy](#the-key-copy). The administrator who turns the passwords on gets the first slot.
Every other administrator gets one at their next sign-in, the only moment
DataRelay knows their password. The **Users** page says who holds a slot and
who gets one at their next sign-in. The audit log records each slot given or
taken away.

- Changing your own password, under **My account** (the menu under your name) with the current one,
  writes your slot anew under the new one. Your own password cannot be set
  from the **Users** page.
- When an owner sets your password, your slot is taken away, and
  you get a new one at your next sign-in.
- When an owner gives you a role below Administrator or deletes your account,
  your slot is taken away.
- The last slot is never taken away: those changes are refused for the only
  administrator who holds one. Another administrator must sign in first, to
  get a slot of their own, or the passwords must be turned off.

### After a restart

The service is running, but only a page that asks for the code in
`start-over-code.txt`, in the data folder, and an administrator's name and
password is served, on <http://localhost:5100> on this machine (or the
port in `DATARELAY_PORT`), not on the network unless
`DATARELAY_KEY_PAGES_ON_NETWORK` is `true`: from far away, use Remote
Desktop. DataRelay writes a new code at each such start, and only the
service's account and the administrators can read that folder: without the
code the page tries no password and counts nothing, so no other account of
this machine can guess one or keep the page waiting. Once the password is
accepted, the start goes on and the stations
run; the audit log records who unlocked and how many wrong answers came
before. After five wrong answers the page waits a minute before the next try,
then twice as long after each further wrong answer, up to 15 minutes. The key
stays open in memory until the service stops.

From a terminal on this machine, `DataRelay unlock` asks for an
administrator's name and password, without echo, and sends them to the
service over its local channel. With `--no-web`, which serves no page, it is
the only way. Run it from a terminal opened as administrator, since the
channel is open only to the service's account and the administrators, and set
`DATARELAY_DATA` to the service's data folder: event 6020 in the log gives
its path.
DataRelay never asks at its own console, even when started by hand. The page
and `DataRelay unlock` go through the same check and count wrong answers
together; `DataRelay unlock` asks for no code, since only those who could
read it reach the channel.

### A forgotten password

If no administrator remembers their password, the same page takes a [key
copy](#the-key-copy) and its password instead, with the code DataRelay writes
to `start-over-code.txt` in its data folder. The key copy's key goes back
under Windows' protection: DataRelay starts by itself again, and an
administrator can turn the passwords back on. No copy of the key under the
forgotten passwords is left, unless something in the data folder does not open
with the key copy's key: the old file then goes to `set-aside`. The key copy
does not change the accounts' passwords: if no owner remembers theirs, set it
once DataRelay has started, with `DataRelay accounts recover` ([a forgotten
password](access-and-audit.md#a-forgotten-password)).

## Moving to a new computer

With a copy of the old data folder and the key copy, everything comes
along: stations, credentials, accounts, the audit log with its chain unbroken,
and the PLC certificates DataRelay trusts. The engine's OPC UA keys and the
HTTPS certificate in the copied folder open again with the key, so the PLCs
keep trusting DataRelay and no new certificate is made.

### With the data folder

1. On the old computer, open **Backup** and export the key copy if you have
   none, or if DataRelay started over after the last one: that copy holds
   another key and will not open this folder. Keep the file and its password
   for step 5.
2. Stop the service, so that nothing is written during the copy, and copy the
   data folder, with the folder `DATARELAY_CONFIG` points at if it is set.
   Leave the old service stopped, or remove it: if it started again, it would
   face the PLCs with the same identity and write an
   audit log of its own.

   ```powershell
   Stop-Service DataRelay
   New-Item -ItemType Directory "D:\DataRelay-folder" | Out-Null
   icacls "D:\DataRelay-folder" /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F"
   robocopy "C:\Windows\ServiceProfiles\DataRelay\AppData\Local\DataRelay" "D:\DataRelay-folder" /E
   ```

   `icacls` leaves the copy to administrators and the system: anybody else who
   could change it would choose which PLCs the new computer trusts. Close the
   folder the same way on the new computer, and delete both copies at the end.

3. Bring the copied folder and the key copy to the new computer. Install
   DataRelay there as in [section 1](#1-install-it), and give the service the
   same `DATARELAY_*` values as before ([Settings](#3-settings)). The script
   has started it once, and with that Windows has created the profile of the
   service's account, where the data goes.
4. Put the copied folder in place of the new one. `/MIR` makes the folder
   identical to the copy, deleting what the first start made there. robocopy
   does not copy permissions unless asked to, so the files take those of the
   service's folder.

   ```powershell
   Stop-Service DataRelay
   robocopy "D:\DataRelay-folder" "C:\Windows\ServiceProfiles\DataRelay\AppData\Local\DataRelay" /MIR
   Start-Service DataRelay
   ```

5. At that start the key will not open (event 6010): it was protected for the
   old computer, so the studio shows only the page that says so. On the new
   computer open <http://localhost:5100>, type the code from
   `start-over-code.txt` in the data folder, choose the key copy, type its
   password and choose **Restore the key**, as described in
   [Where the data is](#where-the-data-is).
6. Once the page says nothing is lost, restart the service. Sign in with the
   old accounts; the audit log goes on from where it stopped, and records who
   put the key back.

Whoever was signed in signs in again.

### From a snapshot and its key copy

Without the old data folder, a snapshot and the key copy holding the key it
was taken under bring back the stations, credentials and accounts, where the
audit log is copied, and DataRelay's own HTTPS and OPC UA certificates, so
the PLCs keep trusting it. The audit log itself and the stations' versions are
not in the snapshot: they start again on the new computer.

1. On the old computer, open **Backup** and take a snapshot and a key copy if
   the page says either is due. A key copy made before a start over holds
   another key and will not open the snapshot.
2. Install DataRelay on the new computer as in [section 1](#1-install-it),
   give the service the same `DATARELAY_*` values as before
   ([Settings](#3-settings)), and restart it.
3. Open <http://localhost:5100> and choose **Restore a snapshot**. From
   another computer, the page asks for the one-time code from the log, as it
   does for the first account. Choose or drop the snapshot and the key copy,
   type their passwords, and choose **Restore**.
4. Both files are opened before anything changes. A wrong password, a file
   of another kind, or a snapshot taken under another key is refused, and
   the new installation stays as it was.
5. The copy's key then takes the place of the key made at the first start.
   That key, and what the first start kept under it, go to
   `set-aside\<date and time>` in the data folder. The audit log's first
   entry records the restore. DataRelay then stops with exit code 3 (event
   6017). The service manager starts it again, and that start puts the
   snapshot in place (event 6012). The page goes on to the sign-in by
   itself: sign in with the old accounts.

DataRelay started from a terminal, not as a service, is not started again:
start it again by hand.

## The studio on the network

With `DATARELAY_LISTEN` set, open the port in the Windows firewall too:

```powershell
New-NetFirewallRule -DisplayName 'DataRelay studio' -Direction Inbound -Protocol TCP -LocalPort 5443 -Action Allow
```

### Behind a reverse proxy

A reverse proxy in front of DataRelay must serve its clients over HTTPS,
send `X-Forwarded-For` and `X-Forwarded-Proto`, and be listed in
`DATARELAY_TRUSTED_PROXIES`. From another computer DataRelay answers only
over HTTPS: a request that reached the proxy over plain HTTP is refused,
whatever it asks for, so the sign-in page is never shown in clear. A
browser gets a short page saying to open DataRelay at its `https://`
address; a program calling the API gets `403` with the code
`access.notEncrypted`. A request through a proxy that is not listed counts
as coming from another computer. The log explains why once (event 6101).
This cannot be switched off.

A proxy on the same computer may connect from `::1` rather than
`127.0.0.1`: list the address it actually uses, or both.

## Reaching SQL Server

DataRelay reaches SQL Server over TCP or named pipes, never through shared
memory: SqlClient uses its own .NET network layer on Windows, as it does on
Linux. A SQL Server on the same machine that accepts only shared memory, as
some SQL Server Express and Developer installations do, refuses the connection
with `error: 35`. Turn on TCP/IP or Named Pipes for it in SQL Server
Configuration Manager and restart its service, or name the pipe in the
connection string (`Server=np:.`).

With Windows authentication, name the SQL Server by its computer name, not by
its IP address: for an address the network layer asks Windows for the wrong
service name and the sign-in fails with "The target principal name is
incorrect. Cannot generate SSPI context." Where only the address will do, add
the service name to the connection string:
`Server=192.168.0.10;Server SPN=MSSQLSvc/sql01:1433;Integrated Security=true`.

## SQL Server with Windows authentication

With `Integrated Security=true` the service signs in to SQL Server as its own
account, with no password stored anywhere:

- a SQL Server on the same machine sees `NT SERVICE\DataRelay`:
  `CREATE LOGIN [NT SERVICE\DataRelay] FROM WINDOWS`;
- a SQL Server on another machine of the domain sees the computer account,
  `DOMAIN\MACHINE$`: create the login for that.

Then grant the login `EXECUTE` on the stored procedures the stations call,
and nothing else.

## SQL Server with a password

When the connection string has to hold a password, sign in to the studio as an
integrator, or a higher role, and choose **Add database**, beside the stations;
the roles below do not see the databases. The window tries the connection before
it is saved. The service encrypts it, in `secrets\` in the data folder, with a
key that only its own account on this machine can open. It can be replaced or
removed but never read back, and the audit log records who changed which
credential, never the value. Saving needs no restart of the service.

- A credential comes only from what is kept here: set on the page, or with
  `DataRelay credentials set <name>` from an administrator's terminal on this
  machine, with `DATARELAY_DATA` set to the service's data folder, which hands
  the value to the service over its local channel, so the service seals it
  with its own key.
- A station that has connected keeps its value, even if its PLC reconnects, until
  it is next applied. Applying is offered only when the station has changed;
  otherwise take it offline and apply it, or restart the service.
- A key copy does not carry credentials (the snapshot holds them, sealed): note
  them where the plant keeps its passwords.

## PROFINET DCP in the search of devices

The search of devices asks each address, and needs nothing more for that.
Finding the PLCs on the cable with
[PROFINET DCP](pieces/profinet.md#on-the-cable), those with no address
included, takes Ethernet frames, which Windows gives only through a driver.
DataRelay uses [Npcap](https://npcap.com) when the computer already has it
and otherwise marks PROFINET as not active, "Npcap missing". It neither
brings Npcap along nor installs it: Npcap's licence does not let a program
redistribute it.

Installing it is the plant's choice, under Npcap's own licence: read it
first, since the free edition limits how many computers it may be on.
Leave "Restrict Npcap driver's access to Administrators only" off in its
installer: the service's account is no administrator, and the window then
says "Npcap refused". Npcap takes effect without restarting DataRelay, at the
next search.

**What it costs.** With that option off, every local account, not DataRelay's
alone, can read every frame that reaches this computer's networks, and send
frames under any address. Where the search by address is enough, leave Npcap
out.

Tried with Npcap on Windows 11, DataRelay run by hand: the test bench
answered. Not tried: under the service's account, and with Npcap limited to
administrators.

## Stopping, and shutting the computer down

Stopping the service (`Stop-Service`, the Services console, an update) lets
every run in flight finish and answer its PLC: up to 75 seconds, after which
the engine logs what it could not wait for and exits. Windows waits for it.

Shutting the computer down or restarting it is different: Windows then gives
all its services a few seconds in all (`WaitToKillServiceTimeout`, 5 seconds
by default) and ends those still running. For DataRelay that is a power cut: a
run in flight gets no answer, the PLC sees its own timeout, and SQL Server
rolls back the database transaction the procedure had left open. Before a
planned restart, Windows Update's included, stop the service first.

## Updating and removing

Read the [changelog](../CHANGELOG.md) first: before 1.0.0 an update may ask for
something to be done. Then download and extract the new release, and run its
`install-service.ps1` the same way. The service keeps its settings, its
account and its data, and stops only while the program is swapped. The program
it ran before stays in `C:\Program Files\DataRelay.previous` until the next
update.

To remove it, with everything it left on the machine:

```powershell
powershell -ExecutionPolicy Bypass -File 'C:\Program Files\DataRelay\uninstall-service.ps1' -KeepData D:\DataRelay-backup   # or -DeleteData
```

A program built from the source has no such script beside it: run
`scripts\uninstall-service.ps1` of the repository the same way.

The script lists what it will remove and asks before it starts. It stops,
without touching anything, when a data folder or one above it is a link: see
where the link leads, then remove the link. It stops and
deletes the service, its event log source, the program folder and the data
folders: the default one and any the service's settings moved elsewhere.
Without `-KeepData` or `-DeleteData` it removes nothing, since the data holds
the audit log, which cannot be recovered once deleted. `-KeepData` first
copies it to a new folder that only administrators can open; if the copy fails,
the service stays, stopped, and the script can be run again with another
folder. That copy keeps the
audit log, but everything encrypted in it, the log included, opens only with the
data key from the key copy once the service's account is gone. Before
uninstalling, export the key copy and keep the copied folder if the
configuration is to live on elsewhere.

Windows keeps the virtual account's profile, `C:\Windows\ServiceProfiles\DataRelay`,
loaded from the service's first start until the machine restarts, even once
the service is deleted. The script registers a task that runs once at the
next start, as SYSTEM: it removes the profile and its registry entry, unless
a service of the same name was installed again meanwhile, and then deletes
itself. It tries for five minutes; if it still fails, the profile stays and
the Application event log says why (source WSH). The data does not wait for
it: it is copied or deleted at once.
