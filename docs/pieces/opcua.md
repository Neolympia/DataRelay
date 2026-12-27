# The OPC UA protocol

What only the OPC UA protocol knows: how a station reaches its PLC over OPC
UA, the certificates, how a start is watched, how much one request carries.
Its last part is the bridge to the [Siemens controller](siemens.md): what an
S7-1500's server does its own way. The rest of the contract is in the
[integrators' guide](../integrators.md) and in
[block transactions](../block-transactions.md).

## The station's section

The `plc` part of a station holds one section, `opcUa`:

```json
"plc": {
  "opcUa": {
    "endpointUrl": "opc.tcp://10.0.5.12:4840",
    "securityPolicy": "Basic256Sha256"
  }
}
```

- `endpointUrl` is an absolute `opc.tcp://` address. Without a port the
  studio completes it with OPC UA's registered one, 4840: an address typed
  as `10.0.5.12` when a station is created becomes
  `opc.tcp://10.0.5.12:4840`. An IPv6 address with a zone, which names a
  network interface, is refused: give a global or unique local address.
- `securityPolicy` is `Basic256Sha256`, `Aes128Sha256RsaOaep` or
  `Aes256Sha256RsaPss`. A new station takes `Basic256Sha256`, which every
  S7-1500 server offers. An unsecured link (`None`, or the field left out)
  is refused. The engine connects only in `SignAndEncrypt`.

### Preparing an S7-1500

In TIA Portal, in the CPU's properties and then loaded into it:

- turn on the OPC UA server, with a security policy the station can name
  (above), and confirm the runtime licence for OPC UA the CPU asks for;
- let an anonymous client in: DataRelay gives no user name, and is known by
  its certificate. Where the project has users and roles, the anonymous user
  needs the right to reach the OPC UA server;
- have the CPU trust DataRelay's certificate: import it among the server's
  trusted clients. It is in `protocols/opcUa/certs/` in the data folder,
  `DataRelay.Engine [<thumbprint>].der`, the one that names no curve, there
  from DataRelay's first start. Accepting every client's certificate by
  itself, which TIA Portal also offers, is for a test bench only;
- leave the data blocks DataRelay uses accessible from OPC UA, and writable
  the tags it writes: the answer, the results, the resets.

## Addresses

A tag's address is the controller's, and names no namespace: the engine adds
it. An address of any other form, `ns=2;s=...` and `nsu=...` included, is
refused when the station is checked.

## Certificates

The engine **never accepts an unknown certificate by itself**. Its own
certificate and the trust stores are in `protocols/opcUa/` inside the data
folder. The data folder is `DATARELAY_DATA`, by default
`~/.local/share/DataRelay` on Linux and `%LocalAppData%\DataRelay` on
Windows. At the first connection to a PLC its certificate lands in
`rejected/`, where DataRelay puts it before reporting the refusal, and the
studio's **PLC certificates** page shows it with the station that presented
it and its SHA-1 and SHA-256 fingerprints, to compare with the PLC's own.
Whoever may manage certificates (a maintainer or a role above, or an account
given the permission) trusts it there - the stations that presented it then
try again at once rather than at the end of their wait - takes trust away
again, which ends the sessions open with it at once, or discards it; each
change goes into the audit log. It is the behaviour the Machinery Regulation
asks for: nothing is trusted without somebody deciding.

Trusting a PLC whose certificate an authority issued trusts that PLC only:
the authority goes to `issuer/`, where it checks the chain without trusting
the other PLCs it signs. Such a PLC is refused until the authority's
revocation list (`.crl`) is in `issuer/crl/`, and the page says so. A change
in `trusted/` and `issuer/` counts from the next connection, so a list
renewed by a script needs no restart. The rejected store
keeps the last five certificates; a PLC pushed out of it comes back at its
station's next attempt.

## Watching the start

- **Subscribed, the default.** One OPC UA subscription carries every tag of
  the transaction's start condition; the condition is evaluated again at
  every change of one of them. A station's start conditions watch at most
  256 tags, which bounds its transactions. DataRelay asks the PLC's server
  for the fastest publishing and sampling intervals, and the server grants
  the minimums set on the PLC. A start then waits about half a sampling
  interval plus half a publishing interval (measured on a simulator), and at
  most one of each. In DataRelay's log, event 2102 gives the publishing
  interval granted and event 2103 the sampling interval granted for each
  start tag.
- **With Overclock.** The engine reads the condition's tags with an OPC UA
  Read every 5, 10, 20 or 50 ms instead; one read per interval and session
  serves every transaction that shares it. Its first read is the initial
  snapshot, then only the values that differ from the last one count as
  changes. A read that fails starts nothing. A tag the server has no value
  for, or whose value its type cannot hold, is reported as a subscription
  would report it.

## A link that stops answering

The OPC UA client asks the PLC's server for its state every 5 s. A link
that drops with a reset, as when the PLC restarts, ends the session at
once. One that goes silent instead, as when a cable is pulled or the PLC is
switched off, is given up within 15 s without an answer: the station leaves
Connected, the log says so with event 2100, and the station connects again
on a new session as soon as the PLC answers. Seen on the test bench through
a link silenced on purpose.

A silence too short for that can still be longer than the PLC keeps the
subscription, 10 s: the session comes back and reads succeed, but no start
would be heard again. When nothing has come from the subscription for that
long, its own keep-alives included, the station gives the session up in the
same way, with event 2113. Seen on the test bench: a silence of 8 s mends by
itself, one of 13 s makes the station connect again.

## Arrays and requests

An array tag is one node, read and written with an OPC UA index range. An
array holds at most 65 535 elements, the most the OPC UA client accepts in
one array. One larger than a request goes in slices, each a range of its
own, joined again before the blocks that follow see it.

No request names more nodes than the PLC's server declares it takes. An
array is one node, however many elements it holds.

## Browsing the PLC

The editor's PLC panel says whether DataRelay reaches a station's PLC with a
TCP connection to the endpoint's port, asked again every 10 s while the
panel is open. A PLC it reaches opens one level at a time, each with a short
session of its own that goes through the same certificate checks as the
station's. On an S7-1500 the levels are its data blocks, a data block's
members, and the elements of structures and arrays. At most two such sessions
are open on one PLC at a time, whoever asks; the others wait their turn.

## The Siemens bridge: an S7-1500's server

What follows is what the OPC UA server of an S7-1500 does its own way, kept
in the bridge (`src/DataRelay.Protocols.OpcUa.Siemens`). The figures were
measured on the test bench, a 1518-4 PN/DP V3.1 and not a physical CPU,
unless another CPU is named.

### How much one request carries

- **By nodes.** 1000 nodes per request on the S7-1500s tried.
- **By size.** No request carries values of more than 1 MiB, counted at
  their largest: a text at its declared length, three bytes a character. An
  S7-1500 refuses a whole read whose answer passes about 2 MiB
  (`BadResponseTooLarge`). The 1 MiB is fixed in the bridge
  (`src/DataRelay.Protocols.OpcUa.Siemens/RequestSizes.cs`).

### What was tried

On the test bench, a 1518-4 PN/DP V3.1 that is not a physical CPU, on the
same computer as DataRelay, so the times compare designs rather than promise a
line's. Each run reads its tags, writes them back to other tags, and answers;
the times are the engine's, median of the runs:

| One run | Time | DataRelay's memory at most |
| --- | --- | --- |
| 65 535 `DInt` as one array tag each way | 75 ms | 100 MB |
| 350 `WString[16382]` full, 16.4 MiB each way | 4.4 s | 150 MB |
| The same, sent as a packet through a stored procedure and back | 4.9 s | 390 MB |

A tag of its own costs about 0.013 ms each way, plus about 1 ms for each
request of 1000 nodes: the most a transaction names, 4096 tags, takes about
60 ms. An array counts as one node however many elements it holds (its
bytes still count against the 1 MiB), so a large table of one type moves 17
to 110 times faster as an array tag than as single tags. Text costs by its
bytes, not by its tags.

### Registered nodes

DataRelay registers every node it reads or writes, so the PLC does not look
its name up at every request. An S7-1500 registers only as many nodes per
session as the maximum set in TIA Portal (10 000 by default on a new 1518;
at most 20 000 on a 1515 or 1516, 50 000 on a 1518), and all the
transactions of a station share them. Past that, the PLC still serves the
other nodes, by name and without an error, at about four times the cost
each: DataRelay logs event 2106 and shows it on the station's tile. Raise
the maximum in TIA Portal, or move large tables to array tags.

### Sampling and the start condition

The minimum publishing and sampling intervals are set in TIA Portal. TIA
Portal V20 refuses minimums below 100 ms on a 1511 to 1516 (below 200 ms for
publishing on a 1511 to 1513); on a 1517 or 1518 it accepts 10 ms. A `Bool`
trigger must stay low for at least one sampling interval: 100 ms or more on
many S7-1500 CPUs, less on the largest ones.

On a CPU 1515F-2 PN with firmware V02.08.03 (sampling 100 ms, the trigger
raised again as soon as the answer was read, 50 requests), 49 starts were
lost with no pause, 8 with a pause of 50 ms and none from 100 ms; with
Overclock every 5 ms and no pause, 36 were still lost.

### A text's length

A `String` or `WString` inside a structure or a UDT is browsed with the
length its type declares. Outside one, at the top of a data block for
instance, OPC UA does not give it, and the node shows `String[?]`: clicking
it asks the PLC, which takes the right to edit and to operate the stations,
and the variable has to be writable from OPC UA ("Writable from HMI/OPC UA"
in TIA Portal). The server writes a value of *n* characters with an index
range past the last character any string can hold (`16383`); an S7-1500
checks the length first, refusing a longer value with `BadOutOfRange` and
one that fits with `BadIndexRangeNoData`, and the variable does not change.
One probe a character past the type's ceiling proves the PLC checks lengths
at all; halving then finds the length in at most 9 probes for a `String`, 15
for a `WString`. Only a single, writable string is probed; any other answer
stops the search, and one that is not Bad means the PLC wrote, which is said
and nothing more is sent. The audit log holds the question before the first
probe and the answer after it. The length found goes with the node from then
on, and fills the rows of that node without a length in the block "+"
appends to. Where the PLC cannot be probed, the length is typed by hand.
