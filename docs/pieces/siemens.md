# The Siemens controller

What only the Siemens controller knows: how a station of an S7-1500 writes
its tags, which types they have, what TIA Portal's files give the editor.
The rest of the contract is in the [integrators' guide](../integrators.md)
and in [block transactions](../block-transactions.md); how the tags travel is
on the page of the protocol, [OPC UA](opcua.md), whose Siemens bridge says
what an S7-1500's server does its own way.

A station of this controller says `"controller": "Siemens"`. The rules here
were tried on S7-1500 CPUs: a physical one and the test bench.

## Addresses

A tag is written as its names joined by dots: `Line.Trigger`,
`Types.Lines[2].Speed`, `MyTag`. A name that is not an identifier (a
letter or `_`, then letters, digits and `_`) keeps its quotes:
`"My DB"."a.b"`. TIA Portal's `"Line".Trigger` and the server's
`"Line"."Trigger"` are read too, as the same tag. Array elements are counted
from 0, whatever bounds the data block declares: on an S7-1500 `Ints[0]` is
the first element of an `Array[1..3]`, and `Ints[3]` is refused. The address
holds nothing of the protocol that carries it (see the protocol's page).

The last member of an address is what linking by name matches:
`DB_Out.Lot` takes the named value `Lot`. The editor's PLC panel names a READ
row from the data block down, the way TIA Portal writes it:
`Types.Recipe.Speed`, `Types.Ints[0]`; that name is also the row's key in a
packet.

## Types

Each type has one spelling, matched with its case (`DInt`, never `DINT`):
another case is refused with the right one. Every spelling is TIA Portal's
but three, and the import from a file reads each of TIA Portal's spellings
of those:

| Station file | TIA Portal |
| --- | --- |
| `DateAndTime` | `Date_And_Time`, `DATE_AND_TIME`, `DT` |
| `TimeOfDay` | `Time_Of_Day`, `TIME_OF_DAY`, `TOD` |
| `Dtl` | `DTL` |

The types, and what each holds:

| Type | Holds |
| --- | --- |
| `Bool` | a bit |
| `Byte`, `Word`, `DWord`, `LWord` | 8, 16, 32, 64 bits, unsigned; an array of `Byte` is binary |
| `SInt`, `Int`, `DInt`, `LInt` | signed integers of 8, 16, 32, 64 bits |
| `USInt`, `UInt`, `UDInt`, `ULInt` | unsigned integers of 8, 16, 32, 64 bits |
| `Real`, `LReal` | floating-point numbers of 32 and 64 bits |
| `Char`, `String` | Latin-1 characters, one byte each |
| `WChar`, `WString` | UTF-16 |
| `Date` | a date |
| `TimeOfDay` | milliseconds since midnight |
| `Time` | a duration, in milliseconds |
| `DateAndTime`, `Dtl` | a moment |

The JSON schema of a transaction with these types, to hand to an AI or to
an editor, is [`siemens.transaction.schema.json`](siemens.transaction.schema.json).

### Texts and characters

- A `String` holds at most 254 characters and a `WString` at most 16382: the
  engine refuses a tag declared longer; for longer texts than a `String`
  takes there is `WString`. Declare each with the length it has in the PLC.
- A `Char` and a `String` hold Latin-1 characters, the first 256 of Unicode
  (`é` is 233 on the PLC); any other is an error (`ValueNotConvertible`). A
  `WChar` holds one UTF-16 code unit, a `WString` Unicode.
- `ErrorMessage` is a `String` (Western characters: everything else becomes
  `?`) or a `WString` (Unicode).

### Dates and times

- `Date`, `DateAndTime` and `Dtl` hold what Siemens gives each type: `Date`
  from 1990-01-01 to 2168-12-31, `DateAndTime` from 1990 to 2089 to the
  millisecond, `Dtl` from 1970 to 2554 to 100 ns (finer nanoseconds are
  dropped when read). The engine writes the weekday that goes with the date
  and does not check the weekday it reads.
- A `TimeOfDay` counts milliseconds, from `00:00:00.000` to `23:59:59.999`;
  anything else is an error (`ValueNotConvertible`). What lies below a
  millisecond is dropped, never rounded.
- A `Time` is a duration in milliseconds, in a packet and towards a
  whole-number parameter.

### The answer and the start

- `ErrorCode` is a `DInt`, `UDInt`, `DWord` or larger: the codes do not fit
  an `Int`.
- A trigger is a `Bool`; a counter for requests one right after the other is
  a `DInt` the PLC increases by one for each request.

## Memory

The text a run carries must fit in the PLC's data memory (60 MB on a 1518)
and in its largest data block (16 MB on a 1518).

## Import from a file

Under the tables of READ ALL and WRITE ALL, "Import from a file" reads the
file TIA Portal writes with "Generate source from blocks" (`.db`, `.scl`,
`.udt`). The rules follow the files TIA Portal V20 generates
(`src/DataRelay.Controllers.Siemens/page/samples/`); on the test bench, the
addresses of three data blocks matched those found by browsing:

- An address is written as a station writes it, for example
  `Types.Lines[2].Speed`.
- Array elements are numbered from 0 whatever bounds the block declares. An
  array of one dimension, of a type DataRelay can pass and of at most 65 535
  elements, is one row of that type with its `Elements` and `Start` (the
  position counted from the first element); any other array gives one row
  per element.
- A `String` or `WString` takes its declared length, 254 when none is
  written: the file also knows the length browsing cannot find.
- A data block of a type, or an instance of a function block, takes the
  members of that definition, when the file holds it. Generate the source
  with its dependent blocks: a type missing from the file is named and left
  out.
- Left out, with a message: members not accessible from OPC UA
  (`ExternalAccessible`), read-only ones in WRITE ALL (`ExternalWritable`), a
  function block's `VAR_IN_OUT`, and types DataRelay cannot pass.
  `VAR_TEMP` and constants are in no data block. If the file holds several
  data blocks, the import asks which one to take, or all.

## A whole transaction

A transaction of this controller, its procedures on [SQL Server](sqlserver.md):

```json
{
  "name": "Workability",
  "start": {
    "all": [
      { "compare": { "tag": { "address": "Line.Trigger", "type": "Int" }, "is": "Equal", "value": "1" } },
      { "any": [
        { "compare": { "tag": { "address": "Line.Ready", "type": "Bool" }, "is": "Equal", "value": "true" } },
        { "not": { "compare": { "tag": { "address": "Line.Manual", "type": "Bool" }, "is": "Equal", "value": "true" } } }
      ] }
    ]
  },
  "variables": [
    { "name": "Valid", "type": "Bool", "initial": "false" }
  ],
  "steps": [
    { "read": { "name": "Order data", "tags": [
      { "as": "OrderId", "address": "Line.OrderId", "type": "DInt" },
      { "as": "StationId", "address": "Line.StationId", "type": "DInt" },
      { "as": "Weights", "address": "Line.Weights", "type": "Real", "elements": 10, "start": 0 }
    ] } },
    { "execute": {
      "procedureName": "dbo.CheckPart",
      "timeoutMs": 5000,
      "inputs": [
        { "parameter": "OrderId", "type": "Int", "from": "OrderId" },
        { "parameter": "Mode", "type": "SmallInt", "value": "2" }
      ],
      "outputs": [
        { "parameter": "Allowed", "type": "Bit", "to": "Allowed" }
      ]
    } },
    { "set": { "variable": "Valid", "from": "Allowed" } },
    { "execute": { "procedureName": "dbo.SavePart", "inputs": [ { "parameter": "OrderId", "type": "Int", "from": "OrderId" } ], "outputs": [] } },
    { "write": { "name": "Valid", "tags": [
      { "address": "Line.Allowed", "type": "Bool", "from": "Valid" }
    ] } }
  ],
  "end": {
    "done": { "address": "Line.Done", "type": "Bool" },
    "error": { "address": "Line.Error", "type": "Bool" },
    "errorCode": { "address": "Line.ErrorCode", "type": "DInt" },
    "errorMessage": { "address": "Line.ErrorMessage", "type": "String", "maxLength": 254 },
    "reset": [ { "address": "Line.Trigger", "type": "Int", "value": "0" } ]
  }
}
```

The trigger is lowered by the PLC program, as Siemens PLC programs usually do,
or by the engine, as in this example, among the resets of END.
