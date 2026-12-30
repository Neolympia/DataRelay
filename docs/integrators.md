# Integrators' guide

For whoever writes the PLC program and the stored procedures that DataRelay
connects. It describes the contract between the two sides: what the engine
does, in which order, and what it expects from the other side.

DataRelay is not a safety function: it has no SIL and no PL, and nothing it
answers may take part in an emergency stop, a guard or a safety interlock.

## Pieces

This guide holds for every PLC and every database DataRelay connects. What
only one kind of PLC, one protocol or one database knows (how a tag is
written, which types it has, how fast the PLC reports a change, how much one
request carries, the procedures' SQL) is on the page of that piece, in
[`docs/pieces/`](pieces/): read the page of your station's controller, of its
protocol and of its database provider beside this one.

## A transaction, step by step

A **transaction** is a small block program, written on the station's page (or
as JSON text in the JSON view). One execution of it is called a **run**.
The blocks, from top to bottom:

- **START** — the condition that starts a run: comparisons on tags
  (`= ≠ > < ≥ ≤`) and events (rising edge, falling edge, change), combined
  with AND, OR and NOT.
- **READ** — one or more tags from the PLC, each with a name the other blocks
  use it by. A read with a name of its own is also a **packet** (see below).
- **EXECUTE** — a stored procedure, with its signature: on the left the input
  parameters and where they take their value from, on the right the output
  parameters and where they put it. A transaction can hold several EXECUTE
  blocks.
- **SET** — gives a value to a local variable, which lasts for one run.
- **WRITE** — one or more tags in the PLC.
- **END** (optional) — the four answer tags, `Done`, `Error`, `ErrorCode`,
  `ErrorMessage`, each optional, and the tags to set back to a value at the
  end of the run (for example the trigger to `0`).

A station names its controller in the required `controller` field. How the
PLC is reached goes in the `plc` part, in exactly one section named by its
protocol. Where the stored procedures run goes in the `database` part: its
`credential` names the credential that holds the connection string, and
exactly one section named by its provider says which kind of database it is;
the credential must have been set for that provider, or the station is not
applied. A running station whose credential is removed, or set again for
another provider, keeps the connection it started with, across
reconnections too; at the next start of DataRelay it stays out, with the
reason. A section's name, like every key of the file, is read whatever its
case. A tag's address and type are written as the station's controller
writes them, and an address of any other form is refused when the station is
checked; the controller's page gives the form and the types.

A run goes like this:

1. The PLC writes its data, clears the previous answer and makes the start
   condition true (for example it raises the trigger).
2. The engine sees the condition pass from false to true (not a condition
   already true when it starts watching: see below), confirms it with a second
   reading if it names more than one tag, and clears, in its turn, the answer
   tags END declares.
3. It runs the blocks in order. Each block has a timeout, the station's or
   one of its own; a timeout is an error like any other, with its own code.
   All of them together, with the two writes of the answer, cannot exceed
   **one minute**: a transaction that could take longer is refused.
4. At the first error it stops: the blocks below do not run.
5. It writes the answer: `Done = true` if everything went well, otherwise
   `Error = true` with `ErrorCode` and `ErrorMessage`, and in the same write
   the resets of END. Without END nothing is written beyond the blocks.

Each procedure commits on its own: if the second of two fails, the first
stays done.

## Packets: thousands of values in one parameter

With hundreds or thousands of tags, one parameter per tag is not practical
(and a database limits how many parameters a procedure takes). A named read,
for example `Inputs`, can go to a single text parameter as a **JSON object**,
one key per tag:

```json
{ "OrderId": 1234, "Recipe": "A7", "Ready": true, "At": "2026-09-25T10:15:00" }
```

In the same way a procedure can return a JSON object in an output parameter,
and a WRITE block takes its values from there by key. Numbers and booleans
are native, and a floating-point value must be a finite number. A date and
time, and a date, are in ISO 8601 (`2026-09-25`, `2026-09-25T10:15:00`, with
optional fractions of a second: not `25/09/2026`, which would read
differently depending on the language), a time of day is `hh:mm:ss.fff`, a
duration is in milliseconds, bytes are in base64. A moment with an offset
from UTC, `Z` included, is an error (`ValueNotConvertible`). A PLC's moment
carries no offset, and DataRelay cannot know which time zone the PLC's clock
keeps, so a procedure whose moments carry one converts them first to the
zone of the PLC's clock. Keys ignore upper and lower case. A missing key is
an error of the run (`PacketKeyMissing`), as is a value that does not fit the
tag's type (`ValueNotConvertible`); extra keys are ignored. A key filled from
the editor's PLC panel carries its path, such as `Types.Recipe.Speed`: a
procedure that opens the packet by JSON path quotes such a key, or reads it
as nested objects. The provider's page shows how a procedure opens and
builds a packet.

## Arrays: many elements in one tag

A READ or WRITE tag with `elements` is an array of its type: that many
elements from `start` (0 when left out), counted from the array's first
element, whatever bounds the PLC declares. On an array whose bounds start at
1, `start` 3 is the fourth element (index 4 on the PLC). It is read and
written as one item of the protocol, which costs the PLC about as much as
one tag, far less than one tag per element.

```json
{ "as": "Weights", "address": "…", "type": "…", "elements": 10, "start": 0 }
```

- An array holds at most the elements the station's protocol accepts in one
  array; the station check refuses a larger `elements`.
- A write takes exactly `elements` values. Fewer or more is an error
  (`ValueNotConvertible`): the PLC's array is never partly written or
  padded.
- An array of bytes is binary: base64 in a packet, a binary parameter
  towards a single parameter. An array of any other type can be used only in
  reads, writes and packets. The station check refuses it as a single
  parameter, in SET, in a local variable, in the start condition and in the
  answer.

In a packet an array is a JSON array, such as `{ "Weights": [1.5, 2.25, 0] }`,
in the order of its elements.

## How much one run can move

Reads and writes are split into requests the PLC accepts: no request names
more items than the PLC declares it takes, and none carries more bytes than
the protocol's bridge to the controller allows, counted at their largest (a
text at its declared length). An array larger than one request is read and
written in slices, each a range of its own, and handed on whole. The
protocol's page gives the figures and what was measured.

A write split into several requests is not all-or-nothing. If one request
fails, the PLC's answer is `10002` (`PlcWriteFailed`): the requests before
it are already written, and those after it are not sent.

A transaction holds at most 64 blocks between its start and its end (so at
most 64 procedures, one for each EXECUTE block), 4096 tags read and written
in all, an array tag counting as one, and 256 local variables. These are far
above what a line needs; the protocol's page gives what the largest costs.

The PLC sets other limits:

- **Memory.** The text a run carries must fit in the PLC's memory; the
  controller's page says where.
- **Time.** A block that exceeds its timeout ends the run with its own code
  (`50001` reading, `50002` in the procedure, `50003` writing), whatever the
  PLC was doing.

## How long until a run starts

A run takes the time the engine needs to see its start, plus the time of its
blocks. The blocks' time grows with tags and requests, as described above;
the time to see the start is set mostly on the PLC.

- **Subscribed, the default.** The engine asks the PLC, through the
  station's protocol, to report every change of the start condition's tags
  as fast as it allows, and the PLC reports them at the fastest interval its
  configuration grants. A start then waits a part of that interval; the
  protocol's page says how much, and where to read the interval granted.
- **With Overclock** (set per transaction, off by default, where the
  protocol offers it). The engine reads the transaction's start condition at
  an interval of a few milliseconds the protocol offers, instead of
  subscribing to it, whatever the PLC grants, so a start waits on average
  half that interval. The PLC answers those reads continuously, even while
  nothing happens; where it already reports at 10 ms or faster, Overclock
  gains nothing.
- **Requests in a row.** A boolean trigger must stay low for at least one
  reporting interval to be seen, and that time adds to every request. A
  start on an integer counter needs no low phase (see the rules below).

## Rules for the PLC program

- **Clear the answer before starting.** The engine does it too, but it does
  not count on others' discipline, and neither should the PLC.
- **Wait for `Done` or `Error` with a timeout, then retry.** An answer can
  fail to come: the link is down, DataRelay is stopped, the start was not
  seen. Make the timeout longer than the timeouts of all the blocks together
  plus twice the station's write timeout, for the two writes of the answer,
  and, when the start condition names more than one tag, one second more:
  an answer names no request, so one that comes after the PLC has given up
  could be taken for the next request's. After the engine
  restarts, a condition already true does **not** start anything: the engine
  reacts only to the passage from false to true, because a trigger still high
  could be a request already served, and waiting is better than a doubled
  transaction. A PLC that receives no answer lowers the trigger and raises it
  again.
- **Keep a boolean trigger low for at least one reporting interval.** The
  engine sees the trigger only as often as the PLC reports it. A trigger
  lowered and raised again between two reports is never seen low, so no run
  starts and the PLC waits until its timeout. The same applies after an
  answer and when retrying after a timeout: the engine does not treat the
  trigger as low just because the answer wrote the reset. Until it has seen
  the trigger low, a trigger still high is the request it just answered. A
  transaction with Overclock reads the trigger at its interval
  instead: the trigger must then stay low for at least that interval plus
  the time one read takes to come back, and high for the same time, since a
  read already on its way reports the value from before. The protocol's page
  gives what was measured.
- **For requests one right after the other, start on a counter.** Make the
  start condition a change block on an integer of at least 32 bits that the
  PLC increases by one for each request, as soon as it has read the answer
  to the one before. A new value stays different until it is reported, so no
  request is missed and nothing has to be kept low; to retry after a
  timeout, the PLC increases it once more.
- **Do not restart while a run is in progress, if it can be avoided.** If it
  happens, only the most recent request is answered: the earlier run, if one
  of its procedures had already started, finishes it on the database but then
  runs no other block and writes nothing to the PLC; if none had started yet,
  it is dropped.
- **`ErrorCode` must be an integer of at least 32 bits**: the codes go beyond
  50000, which does not fit a 16-bit integer. The engine refuses a
  configuration with a narrower tag.
- **`ErrorMessage`** is a text tag. A text type that holds only some
  characters turns every other into `?`. The message is always in English
  and starts with the code, so even when it is cut short it still tells
  which error it is.
- A text tag is declared in DataRelay with the same length it has in the
  PLC. A value that does not fit is never truncated: it is an error
  (`ValueNotConvertible`). The engine refuses a tag declared longer than its
  type can be on the PLC. For a text whose length browsing does not give,
  the editor's PLC panel can ask the PLC, where the protocol allows it,
  without changing its value.
- **A character type holds only the characters its controller allows**; any
  other is an error (`ValueNotConvertible`).
- **Dates and times hold what the controller gives each type**: a range,
  and a step below which nothing is kept. A value outside its range is an
  error (`ValueNotConvertible`); what lies below a type's step is dropped,
  never rounded. The PLC stores whatever it is sent, so a date it holds that
  is no real moment (a 13th month, 30 February) is an error when the engine
  reads it, and in a start condition a run that answers
  `ValueNotConvertible`; the next real date counts as a change.

## Rules for the stored procedures

- **Idempotent.** The same procedure can run twice for the same request: when
  the PLC retries after a timeout, or when it restarts during a run. Run again
  with the same data it must not create duplicates: for example, insert a
  piece only if that `PieceId` does not exist yet.
- **Transactional.** All or nothing, inside a database transaction, so an
  error halfway leaves no partial state. A database transaction the
  procedure leaves open, because it failed or its block ran out of time, is
  rolled back by DataRelay; the provider's page says how.
- **Errors are reported as errors of the database.** The procedure's return
  value is not read; the error's message ends up in the detail of
  `ErrorMessage`.
- **No NULL towards a tag.** A NULL has no matching value in a PLC tag, and it
  is treated as an error.
- **No timeout of their own to rely on.** The limit is the EXECUTE block's
  timeout, configured in DataRelay.
- **The signature in the EXECUTE block is the real one**: the parameters'
  names, side (input or output) and types as the procedure declares them.
  Which PLC types go into which parameter types is on the provider's page.
  A boolean towards an integer parameter arrives as `1`/`0`. Dates and times
  go only into parameters of the same meaning: a date or a date and time to
  and from a date or a date and time (a date and time into a date keeps its
  day), a time of
  day to and from a time of day, and a duration to and from a whole-number
  parameter as the milliseconds it counts, as in a packet. A parameter whose
  moments carry an offset from UTC takes no tag and goes to none: a PLC's
  moment has no offset (see the packets above), so the procedure declares
  one without an offset and converts.
  The studio checks this when a station is applied: a parameter named,
  typed or placed differently from the procedure stops it. So does a
  procedure the station's login cannot see. A parameter the block leaves
  out is a warning, since it may have a default. A procedure changed after
  its stations were applied is not checked again until they are applied
  again. If the database cannot be reached or does not answer in time, the
  station is applied unchecked and the audit log says which procedures.
- **A value goes into a parameter as it is, or not at all.** A number past
  the parameter's range, a number with more integer digits than the
  parameter has room for, a text, a packet or a byte string longer than the
  parameter's size, a date before the earliest the parameter holds: each
  stops the run before the procedure is called (`ValueNotConvertible`). A
  fixed value the parameter cannot hold is refused when the station is read.
  Where a tag's type has values the parameter cannot hold, or a packet goes
  into a text with a size, the editor warns: the station still runs, and
  stops only on a value that does not fit. A text's size is counted in
  characters. The provider's page says what its parameters do beyond this.

## The message to the PLC

When a transaction fails the engine writes a single line in the
`errorMessage` tag, always in English, made of three parts: the numeric code,
the sentence and the technical detail of the error.

```
E20001 The stored procedure reported an error. Invalid object name 'dbo.Batch'.
```

The order is deliberate: when the tag is shorter than the message, the cut
starts from the end, so the detail is lost and what the person at the panel
needs survives. The studio shows the whole message, also for a transaction
with no `errorMessage` tag. The sentences are in
`src/DataRelay.Engine/Diagnostics/DiagnosticText.resx`. The PLC receives no
translations: a PLC tag is an awkward place for other scripts, and one
language on every panel makes a support call about "E20002" the same
conversation in every country. The translations are in the web page.

The text is also fitted to the tag that must hold it: what a text type
holds, and what becomes `?` when it cannot, is on the controller's page in
[`pieces/`](pieces/). The line breaks in the database's and the protocol's
messages become spaces, because a panel would show them as little squares.

## Error codes

The code goes into the `ErrorCode` tag. The numbers are grouped by origin in
blocks of ten thousand and never change: a new code is added in its block, an
old one is never reused. `ErrorMessage` holds
`E<code> <sentence> <technical detail>`.

| Code | Name | Sentence |
| --- | --- | --- |
| `10001` | `PlcReadFailed` | The input tags could not be read from the PLC. |
| `10002` | `PlcWriteFailed` | The PLC refused a write. |
| `10004` | `PlcConnectFailed` | The PLC could not be reached. |
| `10005` | `PlcTagNotFound` | A configured tag does not exist on the PLC. |
| `10006` | `PlcWatchFailed` | A tag of the start condition could not be watched on the PLC. |
| `20001` | `ProcedureFailed` | The stored procedure reported an error. |
| `20002` | `DatabaseUnreachable` | The database is unreachable. |
| `30001` | `HandshakeWriteFailed` | The answer could not be written back to the PLC. |
| `40001` | `ValueNotConvertible` | A value does not fit the data type it was configured with. |
| `40002` | `TriggerValueIncomparable` | The trigger value cannot be compared with its condition. |
| `40003` | `PacketKeyMissing` | A packet from the stored procedure lacks a value a tag needs. |
| `40004` | `PacketNotJson` | The stored procedure returned a packet that is not a JSON object. |
| `40005` | `PacketTooLarge` | The stored procedure returned a packet that is too large. |
| `50001` | `ReadTimeout` | Reading the input tags took too long. |
| `50002` | `ExecuteTimeout` | The stored procedure took too long. |
| `50003` | `WriteTimeout` | Writing to the PLC took too long. |
| `90001` | `UnexpectedFailure` | The engine hit an unexpected failure. |

Blocks: `10000` PLC, `20000` database, `30000` answer to the PLC, `40000`
data type, `50000` timeout, `90000` internal engine error.
`HandshakeWriteFailed` by definition never reaches the PLC: it ends up in the
logs, and the engine reconnects. Nor do `PlcConnectFailed` and
`PlcWatchFailed`, met before any run: they are in the logs and on the
station's page.

- A tag the PLC does not have answers `10001` when it is read and `10002`
  when it is written, with its address in the detail; `10005` is the
  answer when the PLC's server does not know the controller's addresses at
  all.
- `20001` and `50002` do not prove that nothing was stored: the procedure may
  have committed before it failed or ran out of time.

The code and the sentence from the table are always in English. The
technical detail that follows is copied from whoever reported the error (the
database's client library, the operating system, the database, the
procedure itself), and its language depends on where the error comes from;
the provider's page says which language each one speaks and how to choose
it.

## Start conditions

| Block | True when |
| --- | --- |
| comparison (`= ≠ > < ≥ ≤`) | the tag satisfies the comparison with the value written |
| rising edge | a boolean has just passed from `false` to `true` |
| falling edge | a boolean has just passed from `true` to `false` |
| change | the tag has just changed value |
| AND / OR / NOT | as in logic: all, at least one, the opposite |

A run starts when the whole condition **passes from false to true**, never
while it stays true: with `Level > 5`, going from 6 to 7 starts nothing,
dropping below 5 and then rising above it does. An event is true only in the
instant it happens, so `rising edge AND Ready = true` starts at every edge
while `Ready` stays true, and a change starts a run at every new value, one
after another. An event under a NOT makes no sense and the engine
refuses it, as it refuses a condition deeper than 8 levels or with more than
64 blocks.

A comparison on a tag that cannot be read is neither true nor false, and so is
a NOT around it: no run starts until the whole condition is certainly true. An
interlock under a NOT that nobody can read therefore holds the run back
([the blocks](block-transactions.md#-start) say what happens when the tag comes
back).

The trigger is lowered by the PLC program, as PLC programs usually do, or by
the engine, by putting it among the resets of END.
