# Block transactions

The design of the transactions written as a program of blocks. It is built,
except for what [What is missing](#what-is-missing) lists. The rules live in
the code, with their reason beside them and the rule above the tests; this
page stays the design, with the reasons for the choices.

In the station file READ and READ ALL are the same step, with one tag or
many, and so are WRITE and WRITE ALL.

## Pieces

This page holds for every controller, protocol and database provider. What
only one of them knows (how a tag is written, how the PLC is watched and
browsed, how a procedure's signature is read) is on the page of that piece,
in [`docs/pieces/`](pieces/), with a whole transaction written out.

## Why

Before the blocks a transaction had a fixed shape: one tag that started it,
the tags read becoming the parameters of a stored procedure, the results
written into the tags, the answer. With the blocks the transaction is built as
a stack read from top to bottom, and it gains what the fixed shape did not
allow: several start conditions, several stored procedures, reads separate
from what the procedures need, helper variables, an optional answer to the
PLC.

## The stack

```
 ▶ START   when ⟨ Trigger = 1 ⟩ AND ⟨ Ready = true ⟩
 ┃
 ┣━ READ ALL   Order data · 248 tags
 ┃
 ┃            ╭──────────── EXECUTE dbo.CheckPart ────────────╮
 ┣━ (OrderId)━┥ OrderId                     Allowed           ┝━(Allowed)
 ┃  (   2   )━┥ Mode                                           │
 ┃            ╰────────────────────────────────────────────────╯
 ┣━ SET   Valid ← Allowed
 ┃
 ┃            ╭──────────── EXECUTE dbo.SavePart ─────────────╮
 ┣━ (OrderId)━┥ OrderId                                        │
 ┃            ╰────────────────────────────────────────────────╯
 ┣━ WRITE ALL  Valid · 3 tags
 ┃
 ■ END    Done · Error · ErrorCode · ErrorMessage · reset Trigger ← 0
```

START is always at the top, END (optional) always at the bottom. Between the
two, the steps — READ, SET, EXECUTE, WRITE — go **in the order that is
needed**: a second procedure can use the results of the first, and the PLC
can be written between one and the other.

There are no loops and no jumps: the stack is walked once, from top to
bottom, and always ends in a time bounded by its blocks' timeouts. It is the
deterministic behaviour the Machinery Regulation asks for, and the reason
there is no "repeat until".

## The data

Every value that crosses the stack has a **name**. A name is born from a read
(READ), from a procedure's output (the connector on the right of EXECUTE) or
from the declaration of a **local variable**. A named value can be used only **below** the block that gave it birth or gave it a
value: this check takes the place of the fixed order, and it is made before
applying, not in the plant.

### Local variables

They are declared for the transaction like a block's interface in a PLC's
programming tool: name, type, initial value. They serve as helpers: they can
be passed to a procedure, filled from a read or from a procedure's output,
set with SET, written to the PLC. **They last for one run only**: at every
start they go back to their initial value, and nothing passes from one run
to the next. What must last lives in the PLC or in the database.

The names of reads, outputs and variables are in a single list: two
different things cannot have the same name, except when a read or an output
fills a variable on purpose.

## The blocks

### ▶ START

The start condition is **composed of simple small blocks** inside START,
like Scratch's conditions:

- **comparison**: a tag and a value — `=`, `≠`, `>`, `<`, `≥`, `≤`;
- **event**: something that happens in an instant — rising edge, falling
  edge, a tag's change of value;
- **AND**, **OR**, **NOT**, which fit into one another.

```
 ▶ START when ⟨ ⟨Trigger = 1⟩ AND ⟨ ⟨Ready = true⟩ OR ⟨NOT ⟨Manual = true⟩⟩ ⟩ ⟩
```

Underneath there is one fixed rule: the run starts **in the instant the
condition passes from false to true**, and does not start again until it
turns false and then true again; otherwise a condition that stays true would
restart the run without pause. An event is true only in the instant it
happens. So:

- `Trigger = 1` AND `Ready = true`: starts when both become true together,
  once;
- `Trigger rising edge` AND `Ready = true`: starts at every rising edge of
  `Trigger`, provided `Ready` is true in that instant;
- `Trigger = 1` OR `Priority = true`: starts when the first of the two
  becomes true.

The values the PLC sends in one answer are judged together, once: a `Trigger`
that rises in the same answer in which `Interlock` closes starts nothing. But a
PLC may look at each tag at a different moment, even in the middle of its scan,
and report the trigger before the interlock that closed just ahead of it. So a
start on a condition that names **more than one tag** is confirmed first: the
tags its comparisons name are read again, and the run starts only if the
condition still holds. A start not confirmed writes nothing to the PLC and
leaves a run in progress alone; if nothing reported since says the condition
turned false, it is read once a second until it is settled. What this asks of the program in the PLC:

- set what a run depends on **before** raising the trigger, and lower the
  trigger before undoing it. The order is enough, in the same scan too: whatever
  was set before the trigger is seen by the reading that follows it. In the
  opposite order the condition is really true for an instant, and may start a run;
- keep the trigger raised until the answer. One compared by its value and
  lowered again before the second reading starts nothing; an event counts as it
  was seen.

The second reading costs next to nothing when the first block is a READ of up to
100 tags, which travels in the same request, and one more request to the PLC
otherwise. A condition on a single tag needs none.

A comparison on a tag that cannot be read is neither true nor false, and so
is a NOT around it: a run starts only on a condition that is certainly true,
so `Trigger = 1` AND NOT `Interlock = true` starts nothing while
`Interlock` cannot be read, while with an OR the side that is true is enough.
When the tag is read again, a request already served does not start a second
time, and one raised meanwhile starts then, if it still stands; a tag that comes
back with the value it had has not changed. A value the PLC sends marked as bad
counts as one that cannot be read. A condition
that could not be known at start-up has to be seen false once before it
starts anything.

An event cannot sit under a NOT: "not rising edge" would be true in every
instant except the edge's, and would start the run at random. To stay
readable the condition has a limit of depth and of small blocks (8 levels,
64 small blocks). The engine's rules hold here too: the values first heard at
start-up start nothing; if the PLC asks again while a run is in progress,
only the most recent request is answered (see below).

**Overclock.** By default the engine subscribes to the condition's tags
through the station's protocol, and sees a change only as often as the PLC
reports it, at the fastest interval the PLC's configuration grants. A
transaction with Overclock reads them instead at an interval of a few
milliseconds the protocol offers; one read per interval and session serves
every transaction that shares it. A read that fails starts nothing.
Overclock is off by default, because the PLC answers those reads
continuously, even while nothing happens, and because it gains nothing where
the PLC already reports at 10 ms or faster.

### READ and READ ALL

**READ** reads a tag and gives it a name: `Line.OrderId → OrderId`.
**READ ALL** reads as many as wanted, even a thousand: in the stack it is a
single line with a name and the number of tags (`Order data · 248 tags`); a
click on it opens the full list right under it, where tags are added,
removed and ordered.

### EXECUTE, with the inputs on the left and the outputs on the right

**EXECUTE** calls a stored procedure and shows its signature: one line per
parameter, with a connector for each.

- **On the left**, a connector for every input parameter: it takes a named value
  (a read, a variable) or a fixed value — `(OrderId) ━ OrderId`,
  `(2) ━ Mode`.
- **On the right**, a connector for every output parameter: it takes the
  name that receives the returned value, a new named value or a local variable —
  `Allowed ━ (Allowed)`. It writes nothing to the PLC: WRITE is there for
  that.

There are no separate preparation blocks: the procedure's signature already
says what goes in and what comes out. Transformations (conversions, current
date and time, concatenations) will come later as pills that attach to the
inputs.

**The signature**: with "Read the parameters" beside the procedure's name,
the studio asks the database for its parameters (name, type, output or not)
with the credential of the station's saved file, and fills the block in the
procedure's order. A parameter the block already has keeps its named value, value
or target and takes the procedure's type; one that changes direction starts
empty on its new side; a new one starts empty; one the procedure no longer
has goes, and the page asks first when that drops a link. A type DataRelay
cannot pass comes in by its name, and the page says so. If the database
cannot be reached — working offline, on the bench without a server — the
parameters are written by hand.

On applying, the studio reads the signature of every procedure the station
calls, again with the station's credential, and compares it with each
EXECUTE block. If the database answers, a parameter the procedure does not
have, a different type, a type DataRelay cannot pass, a different side, or a
procedure the login cannot see stops the station, with the error under the
field to change. A parameter the procedure has and the block leaves out is
only a warning: the database may not say whether a parameter has a default
(the provider's page says), so the call may still work. If the database does
not answer within 5 seconds for the whole station, the station is applied
with a warning, and the audit log's entry names the procedures left
unchecked.

Checks before applying: every input has a named value or a value, and the types are
compatible. An output left unattached is dropped with a warning; a named value read
and never used is a warning, not an error.

**Several procedures in the same transaction**, **each on its own**: every
procedure commits its own work as soon as it finishes. If the second fails,
the first stays done, and what has already been written to the PLC stays
written. Whoever writes the procedures must know it and plan how to repair
work left halfway: the integrators' guide says so plainly.

### SET

Gives a local variable a named value or a fixed value: `Valid ← Allowed`,
`Attempt ← 1`. Calculations will come with the transformations.

### WRITE and WRITE ALL

The mirror of READ: they carry data into the PLC, one tag or many,
`Line.Allowed ← Allowed`. A block of its own, placed where it is needed.

### ■ END (optional, with a warning when missing)

The answer to the PLC, all optional: **Done** (bit), **Error** (bit),
**ErrorCode** (integer of at least 32 bits), **ErrorMessage** (string).
These tags are cleared at the start of every run, before its blocks act on
anything, and at the end receive the outcome.

On top of that: **reset**, a list of tags to set back to a value at the end
of the run, for example `Line.Trigger ← 0`: with several conditions it
must be said which tag and with which value.

Without END the transaction is saved and applied, but the studio warns that
the PLC will know neither when it has finished nor whether it went wrong. The
engine records the outcome in its state and in the log all the same.

## Many data

A transaction can move a thousand or two thousand values. A database limits
the parameters a procedure takes, and two thousand pills attached one by
one are not readable: hence four tools.

### Packets in JSON

READ ALL also produces a **packet**: in the stack it is a single pill
(`Order data · 1000`) that attaches to **one single parameter** of the
procedure, a text with no size limit. The engine puts into it a JSON object
with one value for every named value of the packet, by name —
`{"OrderId": 42, "Weight": 12.5, …}` — and the procedure reads it with the
database's JSON functions (the provider's page shows how). On the way back
the opposite holds: a text output holding a JSON object becomes a packet,
and WRITE ALL carries it into the PLC matching the keys to the tags
**by name**.

```
 ┣━ READ ALL   Order data · 1000 tags
 ┃               ╭──────────── EXECUTE dbo.NextPart ───────────╮
 ┣━ (Order data)━┥ Data   packet                       Specs  ┝━(Specs)
 ┃               ╰──────────────────────────────────────────────╯
 ┣━ WRITE ALL  from packet Specs · 250 tags, by name
```

In the JSON numbers and bits are numbers and `true`/`false`, texts are
strings, dates and times are ISO 8601, bytes base64. A WRITE ALL tag without
the matching key in the packet is an error of the run (the PLC does not
receive half a value), an extra key in the packet is ignored. In the file a
packet input is
`{ "parameter": "Data", "type": "…", "fromPacket": "Order data" }`,
a packet output `{ "parameter": "Specs", "type": "…", "toPacket": "Specs" }`,
with the provider's text type, and WRITE ALL says `"fromPacket": "Specs"`.

### Linking by name

In EXECUTE a button links every input to the named value with the same name and
gives every output to a named value of its parameter's name (a new one, or the
variable so named); in WRITE ALL it links every tag to the named value named as
the last member of its address, as its controller reads it (an address
ending in `Lot` takes `Lot`), or, writing
from a read's packet, to the key so named. The data are those a block may
use: the local variables and what the blocks above name, matched whatever
the case. The link is written into the file in full, as if made by hand: no
implicit rule, and the change log shows exactly what goes where.

A row already linked to something else is linked again, once the page has
asked and named the rows that change; a row with no named value of its name keeps
what it had. A row that moves a whole packet keeps it, an output whose name
a block above already took stays as it was (the engine would refuse the
link), and a packet a procedure fills links nothing, since its keys are
known only as the run goes. Below the button the block counts the rows
(`998 linked · 2 to link`); the table keeps one line per row.

### Import from a file

Under the tables of READ ALL and WRITE ALL, "Import from a file" takes a file
of the controller's own tool and appends a row per member, the way the "+" of
the PLC panel does. It is offered when the station's controller reads such
files. It needs no PLC: the controller's script for the page reads the file in
the browser, so the file, which may hold much of the PLC's program, never
reaches the server, and the rows are validated at saving like any others.
(For contributors: `IController.OpenPage`, the contract in
`src/DataRelay.Engine/Pieces/ControllerPage.d.ts`.) The page of each
controller says which files it reads and how.

A file the reader does not understand adds nothing and names the line where
it stopped. The rows stop at the most a transaction may name, counting those
already in the table.

### Browse the PLC

Beside the transaction editor a panel lists the PLC of every saved station,
with whether DataRelay reaches it, asked again every 10 s while the panel is
open. A PLC it reaches opens into its tree one level at a time, structures
and arrays into their elements, as the station's protocol browses it (see
its page).

A node goes into a block by dragging it onto a table (READ, WRITE, the
answer's resets: appended) or onto a tag field (the start condition, the
answer, a row: filled), or by its "+", which appends to the READ or WRITE
opened last. A structure or an array brings every leaf below it, at most as
many as a transaction may name; an array of one dimension and a known type,
of at most the elements the protocol accepts in one array, comes whole as
one row of its type, whose `Elements` and `Start` can be changed; a leaf of
a type DataRelay cannot pass is named and left out. A node already in the
table is not added again. A READ row is named from the top of the PLC's tree
down, the way its controller writes it. Nodes of any station's PLC can be
inserted, and the validator does not see a tag taken from the wrong PLC.

A text comes with the length its type declares. Where browsing does not
give it, the node shows its type with `[?]`: clicking it asks the PLC, where
the protocol can ask without changing the value, which takes the right to
edit and to operate the stations. The audit log holds the question before
the PLC is asked and the answer after it. The length found goes with the
node from then on, and fills the rows of that node without a length in the
block "+" appends to. The protocol's page says how the PLC is asked.

### Paste from Excel

Cells copied from a spreadsheet are pasted into any table of the editor as
a spreadsheet takes them: from the cell holding the cursor, to the right and
downwards, replacing the cells they cover and adding the rows missing, with
no question asked (nothing is kept until **Save**). Each cell is taken as the
same text typed: an empty cell empties its field, a source or a target keeps
the kind its row has. Cells past the last column are left out; below the
table the page counts the lines pasted and the columns left out. A single
cell is pasted by the browser, as into any field.

The clipboard's text is the one spreadsheets write: cells split by tabs,
lines by line breaks, a cell holding a line break, a tab or a quote between
quotes. A cell that only starts with a quote, such as an address whose names
are quoted, is kept as written. No first line is taken for a header: the
integrator copies the data only.

## When something goes wrong

A block that fails (an unreadable tag, a database that does not answer, a
timeout, a wrong type) interrupts the stack and jumps to END with
Error = true, the code and the message, with the codes in blocks of 10000.
The steps above the failed one stay done: procedures committed, tags
written.

A procedure that has started is not interrupted from outside: it listens only
to its timeout. When that runs out it is cancelled, and a database transaction
it left open is rolled back.

**Most recent request.** If the PLC asks again while a run is in progress,
the old run stops at the first safe point: a step not yet started does not
start, a procedure already started finishes, but afterwards nothing more is
written to the PLC and no answer is given. The new run starts with the new
data.

**Timeout per block**: every READ, EXECUTE and WRITE has its own; when it is
missing, the station's default holds.

## The station file

The station's JSON, encrypted on disk, stays the only truth: the blocks are a way to see and
edit it, and their positions are not saved (the stack lays itself out). The
shape of a transaction, with each address and type left to the station's
controller and each parameter's type to its provider (`…`); the page of each
controller writes a whole one out:

```json
{
  "name": "Workability",
  "start": {
    "all": [
      { "compare": { "tag": { "address": "…", "type": "…" }, "is": "Equal", "value": "1" } },
      { "any": [
        { "compare": { "tag": { "address": "…", "type": "…" }, "is": "Equal", "value": "true" } },
        { "not": { "compare": { "tag": { "address": "…", "type": "…" }, "is": "Equal", "value": "true" } } }
      ] }
    ]
  },
  "variables": [
    { "name": "Valid", "type": "…", "initial": "false" }
  ],
  "steps": [
    { "read": { "name": "Order data", "tags": [
      { "as": "OrderId", "address": "…", "type": "…" },
      { "as": "Weights", "address": "…", "type": "…", "elements": 10, "start": 0 }
    ] } },
    { "execute": {
      "procedureName": "dbo.CheckPart",
      "timeoutMs": 5000,
      "inputs": [
        { "parameter": "OrderId", "type": "…", "from": "OrderId" },
        { "parameter": "Mode", "type": "…", "value": "2" }
      ],
      "outputs": [
        { "parameter": "Allowed", "type": "…", "to": "Allowed" }
      ]
    } },
    { "set": { "variable": "Valid", "from": "Allowed" } },
    { "write": { "name": "Valid", "tags": [
      { "address": "…", "type": "…", "from": "Valid" }
    ] } }
  ],
  "end": {
    "done": { "address": "…", "type": "…" },
    "error": { "address": "…", "type": "…" },
    "errorCode": { "address": "…", "type": "…" },
    "errorMessage": { "address": "…", "type": "…", "maxLength": 254 },
    "reset": [ { "address": "…", "type": "…", "value": "0" } ]
  }
}
```

Overclock is `"overclock": 10` beside `"end"`, in milliseconds; left out,
the start is subscribed to.

A single READ is a `read` with one tag only; the same for WRITE. A tag with
`elements` takes that many elements of a PLC array, beginning at `start`
(0 when left out), counted from the array's first element.

## The engine

- The condition's tags are watched through the station's protocol; the
  condition is evaluated again at every change of one of them. With
  Overclock, one read per interval and session takes the subscription's
  place: its first read gives the first values, then only the values that
  differ from the last one count as changes. A tag the PLC has no value
  for, or whose value its type cannot hold, is reported as a subscription
  would report it.
- The steps run in order. Reads and writes are split into requests by the
  items the PLC declares it takes in one and by size, as the protocol's
  bridge to the controller sets it. An array tag is one item with a range.
  One larger than a request goes in slices, each a range of its own, joined
  again before the blocks that follow see it.
- The hot revision per transaction stays: a changed transaction restarts by
  itself, the others do not notice.
- A station's start conditions watch at most the tags its protocol declares,
  which bounds its transactions. A transaction holds at most 64 blocks
  between its start and its end, so at most 64 procedures, 4096 tags read
  and written (an array tag counts as one) and 256 local variables; with the
  one-minute ceiling on a run, these keep a mistaken file from asking the
  engine for something absurd, and are checked on loading like the rest.
- The validated model (`StationParser`) refuses on loading what cannot work:
  a START without a condition, too deep or with an event under a NOT, data
  used before they are born, duplicate names, parameters with neither named value
  nor value, incompatible types, an error code on fewer than 32 bits.

## The editor

The studio shows the transaction in two views of the same unsaved program.
The list shows the start written out in full, the local variables, one line
per step top to bottom as they run, and the end; what validation found sits
under the line its path names, and what belongs to no line stays above. The
JSON shows the transaction exactly as it is in the station file, in a code
editor (CodeMirror, MIT licence), with nothing to translate between what is
seen and what is saved; while its text is not valid, the list keeps the last
text that was. Whoever prefers having an
AI prepare the transaction pastes its text there. Text that is not valid JSON
cannot be saved until it is corrected. The JSON schema of the format (the
formal description of fields and types) is generated from the contracts,
drives completion and errors in the text, and is in
[`transaction.schema.json`](transaction.schema.json) to hand to an AI so that
it produces valid transactions. That one leaves a tag's type open; each
controller has its own in [`docs/pieces/`](pieces/), listing its types as it
writes them, and the editor completes against the one of the station's
controller.

There is no graphical editor: dragging blocks on a canvas fits a few blocks
badly and a READ ALL of hundreds of tags not at all. A step's line opens into
a form, several at once to compare them: SET with its variable and source,
READ and WRITE with a table of their tags, EXECUTE with a table of inputs and
one of outputs; the local variables open into a table of their own. A tag's
or a variable's PLC type is chosen from the list the schema gives, so the
page holds no copy of it. A change in a form is the program's text at once,
in the file's layout; text left half-typed in the JSON gives way to it.
A new step is added empty after the last one and opens; a step moves one
place at a time, up or down, with buttons rather than by dragging, and is
removed only once confirmed, since nothing but leaving the program unsaved
brings it back.

The start opens into a tree of boxes, one per block: AND and OR hold their
parts below them, NOT the block it negates, a comparison or an event its
tag. A block's kind is chosen from a menu and keeps what fits: AND and OR
swap keeping their parts, a leaf turned into AND, OR or NOT becomes the
first block inside it, a comparison and an event keep their tag; a change
that would lose blocks inside asks first. The page does not repeat the
engine's rules on conditions (no event under NOT, the limits of depth and
blocks): the server names what breaks them under the START line. The end
opens into its four answer tags and a table of resets. A start removed, or
an answer left with nothing, leaves the file, so the server reports it as
missing rather than accepting an empty block.

Below the start's tree, Overclock is a switch and, once on, a choice of the
intervals the station's protocol offers, the second fastest when first
switched on; a protocol that offers none shows no switch. While it is on, the page says
what it costs: the number of reads a second the PLC answers (1000 divided by the
interval, shared by the station's transactions with the same interval), that
it answers them even while nothing happens, how long the start signal must
hold, and that it gains nothing where the PLC already reports at 10 ms or
faster. It states the mechanism, never a measured time. Switched off, the
key leaves the file. The transaction's tile shows its interval, and the
station's tile counts its transactions with Overclock: from what runs when
the station runs, from the file otherwise.

## What is missing

- The length of a text at the top of the PLC's tree, where the protocol
  does not give it, the PLC cannot be asked (asking it needs a
  single writable text and a PLC that checks lengths) and no file imported
  holds it: it is typed by hand.
