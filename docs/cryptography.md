# Cryptography and threat model

Which algorithms DataRelay uses, where, under which key and how each one can
be replaced; then whom each way of keeping the key protects from, and what it
does not protect.

DataRelay writes no cryptography of its own. It calls .NET's, which is the
operating system's: CNG and Schannel on Windows, OpenSSL on Linux. OPC UA's
secure channel comes from the OPC Foundation's library, and the connection to
SQL Server from Microsoft's SqlClient.

## The keys

Everything starts from one **data key**: 32 random bytes, made at the first
start and kept in `secrets/data.key` in the data folder, never in the clear.

| Key | Where it comes from | What it is for |
| --- | --- | --- |
| Data key | The system's random generator | Seals everything DataRelay keeps |
| What protects the data key | One of the [three ways](#whom-each-way-of-keeping-the-key-protects-from) below | Opens the data key, and nothing else |
| Passwords of DataRelay's own private keys | Drawn from the data key with HKDF-SHA256, one for each use | Keep the private keys of its HTTPS and OPC UA certificates |
| Key of the log aliases, key of the slots' names | Drawn from the data key with HKDF-SHA256, one for each use | Name things in the process logs, and the administrators in the key's file, without revealing them |
| Session keys | Made by ASP.NET Core Data Protection, a new one every 90 days | Protect the session cookie |

A key drawn with HKDF gives away neither the data key nor another drawn key.

## What is kept

| What | Algorithm | Key |
| --- | --- | --- |
| Stations, their versions and their approvals, whether four eyes are on, credentials, accounts, sign-in locks, closed sessions, the audit copy's settings, the alias dictionary, session keys | AES-256-GCM, a new random 96-bit nonce at each save, 128-bit tag | Data key |
| Audit log | Each line AES-256-GCM as above, carrying the SHA-256 hash of the entry before | Data key |
| Data key, on Windows | DPAPI for the account DataRelay runs as | Windows' own |
| Data key, on Linux | AES-256-GCM | The 32 bytes handed over at each start |
| Data key, under the key passwords | AES-256-GCM, one slot for each administrator and owner, all of them under DPAPI or the handed-over key as above | PBKDF2-SHA256 of the password, 600,000 iterations, 128-bit salt |
| Key copy | AES-256-GCM | PBKDF2-SHA256 of its own password, as above |
| Snapshot | AES-256-GCM; under a password, a second layer like the key copy's | Data key, and the password if there is one |
| Session cookie, in the browser | AES-256-CBC with HMAC-SHA256 | Session keys |
| Session proof, in the page's own storage | SHA-256 of 256 random bits: only the hash is in the cookie | None |
| Account passwords | PBKDF2-SHA256, 600,000 iterations, 128-bit salt: only the hash is kept | None |
| Keys of service accounts | SHA-256 of 256 random bits: only the hash is kept | None |
| DataRelay's own HTTPS private key | PKCS#12, AES-256-CBC with HMAC-SHA256 | Password drawn from the data key |
| DataRelay's own OPC UA private keys | PKCS#12, AES-256-CBC with HMAC-SHA256 | Password drawn from the data key |

Every sealed file is tied to its kind and its name: changed, or put in the
place of another, it does not open. A line of the audit log is tied to its
month.

The OPC UA library writes its private keys with triple DES and HMAC-SHA1.
DataRelay rewrites them at the same start, and at the next start those an
earlier version left, keeping the certificates. Keys in
`protocols/opcUa/set-aside/`, put there because they belong to another data
key, stay as they were: DataRelay no longer has their password. In every case
the password is 256 random bits, so it cannot be guessed as a person's can.

Not encrypted, because not secret: the public certificates in
`protocols/opcUa/`. They do show which PLCs DataRelay trusts.

## What crosses the network

| Link | Protection |
| --- | --- |
| The studio, from other computers | HTTPS only, TLS 1.2 or 1.3. DataRelay's own certificate is ECDSA P-256 with SHA-256, for two years |
| The studio, on the same computer | Plain HTTP on `localhost`, which does not leave the computer |
| The terminal's commands | The local channel: a named pipe or a Unix socket that only DataRelay's account and the system's administrators can open |
| PLC, over OPC UA | Always signed and encrypted, with the station's policy (below). DataRelay's certificate for these is RSA 2048 with SHA-256; the library also makes four on elliptic curves, which none of these policies uses |
| SQL Server | Always encrypted: a connection string that turns encryption off is refused. Its certificate is checked unless the connection string says `TrustServerCertificate=true`, which leaves the link open to whoever can put themselves in the middle |
| Audit log copy | Syslog over TLS, in the versions the system allows; the server's certificate and name are always checked, its revocation is not |
| The search for devices | None: SNMP v1 and PROFINET have no encryption. It only reads, and what it finds is a hint, never trusted. An SNMP community crosses the network in the clear |

The three OPC UA policies, strongest first:

| Policy | Key exchange | Signature | Messages |
| --- | --- | --- | --- |
| `Aes256Sha256RsaPss` | RSA-OAEP with SHA-256 | RSA-PSS with SHA-256 | AES-256-CBC, HMAC-SHA256 |
| `Basic256Sha256` | RSA-OAEP with SHA-1 | RSA PKCS#1 v1.5 with SHA-256 | AES-256-CBC, HMAC-SHA256 |
| `Aes128Sha256RsaOaep` | RSA-OAEP with SHA-1 | RSA PKCS#1 v1.5 with SHA-256 | AES-128-CBC, HMAC-SHA256 |

In all three the session's keys travel under the two RSA keys. Whoever
records the traffic and later gets both private keys, DataRelay's and the
PLC's, can read it.

## Quantum computers

A large enough quantum computer would break RSA and elliptic curves, so
traffic recorded today could be read then. AES-256, SHA-256 and what DataRelay
keeps on the disk under them do not depend on either.

**The studio's HTTPS.** TLS 1.3 has a hybrid key exchange, X25519MLKEM768,
which holds as long as either X25519 or ML-KEM does. DataRelay does not
choose the exchange: it takes what the system's TLS offers.

| Where DataRelay runs | X25519MLKEM768 |
| --- | --- |
| The container image | Used with a client that offers it, with nothing to set. Seen on 20 December 2026 |
| Linux, as a service | From OpenSSL 3.5, which offers it by default. Tried only in the container |
| Windows 11 24H2 and later, Windows Server 2025 | Off by default in Windows, also with the updates that bring it. Seen off on 20 December 2026, on Windows 11 build 26300; not yet tried turned on |

On Windows it is a setting of the whole computer, not of DataRelay: the group
`x25519_mlkem768`, put first in the group policy *ECC Curve Order* or with
PowerShell's `Enable-TlsEccCurve`. Microsoft lists
[the groups and the ways to turn them on](https://learn.microsoft.com/en-us/windows/win32/secauthn/tls-supported-groups-in-windows-11-24h2-and-later).
It changes every program that uses Windows' TLS, so try it away from the
plant first.

To see what a DataRelay answers with, from a computer with OpenSSL 3.5:

```bash
openssl s_client -connect <host>:5443 -groups X25519MLKEM768 </dev/null | grep group
```

`Negotiated TLS1.3 group: X25519MLKEM768` means it is in use; `<NULL>` means
it is not offered.

**The rest.** The certificates are still classical, the studio's included:
that matters only once such a computer exists, since a signature cannot be
forged afterwards on a conversation already over. None of the OPC UA policies
above is post-quantum, so those links can be recorded today and read then:
keep the PLCs on a network of their own.

## How each one is replaced

Earlier formats are not read, so a change of algorithm is a new version of
DataRelay, and its changelog says what to do.

| What | How it changes |
| --- | --- |
| TLS versions, ciphers and key exchanges | With the system's updates and settings; DataRelay only refuses anything below TLS 1.2 on its own HTTPS |
| The studio's certificate | Any the system's TLS accepts, given in `DATARELAY_HTTPS_CERT` |
| A PLC's policy | In the station; a new one needs the OPC UA library to support it |
| Iterations of the account passwords | Each hash says its algorithm and its cost, so the count can be raised and the old hashes still verify |
| Key copy, snapshot and key slots | Each file starts with a header naming its format |
| Sealed files | One class seals and opens them all (`DataSeal`) |
| What protects the data key | Turning the key passwords on or off: only `data.key` is written again, the sealed files stay as they are |
| The data key itself | Not yet possible without starting over (see the [roadmap](../ROADMAP.md)) |

## Whom each way of keeping the key protects from

| Who has | DPAPI (Windows) | Key handed over (Linux) | Key passwords |
| --- | --- | --- | --- |
| A copy of the data folder, or a backup of it | Protected | Protected, if the handed-over key is not in the same backup | As without them; together with the handed-over key, protected as far as the administrators' passwords are hard to guess |
| The computer's whole disk, stolen | Not to be counted on without BitLocker | With systemd and the TPM, protected. With systemd and no TPM, or a container's secret in a file, not protected without an encrypted disk | Protected as far as the administrators' passwords are hard to guess |
| Another account on the running computer, not an administrator | Protected | Protected; in a container, members of the `docker` group count as administrators | Protected |
| An administrator of the running computer, or a program running as DataRelay's account | **Not protected** | **Not protected** | **Not protected** once unlocked: the key is in memory |

- **The key passwords cost a person at every restart**: nothing runs until an
  administrator unlocks the key. Whoever has the file and can open what the
  system protects, as with the whole disk, can guess them at leisure, and
  600,000 iterations only slow that down, so a long password is what protects.
  The weakest administrator's password counts.
- **A key copy** opens an installation's data wherever it is: keep it away from
  the snapshot and the data folder, under a password not used elsewhere.
- **The guides** say how to set up each way: [Windows](windows-service.md),
  [Linux](linux-service.md#5-make-the-key-that-protects-the-data-key),
  [container](container.md#2-the-key-that-protects-the-data-key), and the
  [key passwords](windows-service.md#key-passwords).

## Who else is considered

| Who | What stops them |
| --- | --- |
| Someone on the network, reading or changing traffic | TLS and OPC UA's secure channel. With DataRelay's own HTTPS certificate, only if the fingerprint was compared with the log's at the first visit |
| A false PLC | An unknown certificate is never trusted by itself: somebody with that right decides, comparing the fingerprint. The certificate's names are not checked against the address, since a PLC's rarely hold it: a PLC already trusted could answer in place of another |
| Someone guessing passwords in the studio | Sign-in locks, and a hash whose check takes the same time for an account that does not exist |
| An account doing more than it should | Every route asks for the power it needs, and an account manages only those below its own: see [roles and permissions](access-and-audit.md#roles-and-permissions) |
| A hostile page open in a browser on DataRelay's computer | Every request to the API needs a header such a page cannot add. One that points its own name at this computer could, and is refused: over loopback only a request sent to `localhost` or a loopback address counts as this computer's |
| Someone reading the process logs | The names of stations, PLCs, servers, databases, logins and procedures are aliases there, once the data key opens; the PLC's tags are not |
| Someone changing the audit log without the data key | Every line is sealed and chained: a line changed, moved or taken out of the middle shows, and so do the newest ones cut off |

## What is not protected

- **The audit log, from whoever can use the data key.** They could rewrite it
  and calculate every hash again: the chain is not signed by anything outside
  DataRelay. What anchors it is the [copy on another
  machine](access-and-audit.md#a-copy-on-another-machine), as long as this
  computer's administrators cannot reach it too. Without that copy, the whole
  folder put back as it was at some moment does not show either, and the oldest
  months taken away show only as a log that begins later.
- **A computer already taken over.** Whoever runs as DataRelay's account or
  as an administrator can do what DataRelay can, PLCs and databases included.
- **What PLCs and databases do with the data** once it has reached them.
- **Being available.** Someone who can flood the network or stop the service
  can stop DataRelay; the PLC program has to cope with no answer.
