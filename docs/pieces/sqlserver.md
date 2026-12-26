# The SQL Server provider

What only the SQL Server provider knows: its parameters' types, how a
procedure opens and builds a packet, what reaches the PLC from its errors.
The rest of the contract is in the [integrators' guide](../integrators.md)
and in [block transactions](../block-transactions.md).

## The station's section

The `database` part of a station names its credential and holds one
section, `sqlServer`, which has no field:

```json
"database": { "credential": "PlantDb", "sqlServer": {} }
```

The credential holds a SqlClient connection string, set for SQL Server. The
connection is always encrypted: a connection string with `Encrypt=False`
(or `Optional`, `No`) is refused when the credential is set. A server whose
certificate no authority signed still encrypts with
`TrustServerCertificate=true`.

A connection string that asks for LocalDB, a user instance
(`User Instance=true`) or a database file (`AttachDbFilename`) is refused as
well: SQL Server would then run as the account DataRelay runs as, and a
procedure could do whatever that account may. One set before this rule keeps
working until it is set again.

With `Integrated Security=true` DataRelay signs in with its own Windows
account to whatever server the credential names. Whoever may set credentials,
an integrator or a role above, can therefore have that account sign in to a
server of their choice: give it no rights beyond DataRelay's own needs.

## Parameters

A parameter's type is written as SQL Server states it, in any case: `bit`,
`tinyint`, `smallint`, `int`, `bigint`, `real`, `float`, `decimal` and
`numeric`, `char`, `varchar`, `nchar`, `nvarchar`, `binary`, `varbinary`,
`date`, `time`, `datetime`, `datetime2`, `datetimeoffset`, with their length
or precision as the procedure declares them (`nvarchar(64)`,
`decimal(10,2)`, `varbinary(max)`). SQL Server accepts at most 2100
parameters per procedure: past a few, a packet goes in one parameter.

- A packet goes into and comes back from an `nvarchar(max)` parameter; one
  that comes back holds at most 4 MB (`DATALENGTH`), or the run ends with
  `PacketTooLarge`. An array of bytes goes to a `varbinary`.
- With a [Siemens](siemens.md) controller, the unsigned types SQL Server
  lacks go into a type one step wider: `UInt` and `Word` into `INT`, `UDInt`
  and `DWord` into `BIGINT`, `ULInt` and `LWord` into `DECIMAL(20,0)`;
  `USInt` and `Byte` already fit `TINYINT`. `Date`, `DateAndTime` and `Dtl`
  go to and from `DATE`, `DATETIME` and `DATETIME2`, `TimeOfDay` to and from
  `TIME`, and a `Time`, a duration, to and from a whole-number parameter
  (`INT` is the natural one) as the milliseconds it counts. A `Time` does not
  go to `TIME`, which is a time of day and holds no negative duration nor
  one of a day or more.
- A `DATETIMEOFFSET` parameter takes no tag and goes to none: the procedure
  declares a `DATETIME2` and converts.
- A procedure the station's login cannot see needs some right on it or on
  its schema, such as `EXECUTE`.
- The studio reads a procedure's signature from the system view
  `sys.parameters`, which does not say whether a T-SQL parameter has a
  default: a parameter the block leaves out is only a warning.
- A value that does not fit stops the run before the procedure is called,
  where SqlClient would fail the call or, as far as is known, cut a text
  short. A date before 1753 into a `DATETIME` is such a value, as is a
  `DInt` of 70000 into a `SMALLINT` or a `Time` into a `TINYINT`. The digits
  of a `DECIMAL` past its scale are not refused: SqlClient fits them to the
  scale.
- A `DECIMAL` output keeps its digits, up to 28 of them: it reaches an
  integer tag, a packet or another `DECIMAL` exactly, and is rounded only
  into a floating-point tag. Fractional digits past the 28th are rounded
  off; a whole part past about 7.9e28 stops the run (`ValueNotConvertible`).
- In a `VARCHAR` whose collation needs more than one byte for a character,
  SQL Server may still cut a text DataRelay counted in characters, so a text
  that is not plain ASCII goes into an `NVARCHAR`.

## Packets in a procedure

A packet is opened with `OPENJSON` (SQL Server 2016 or later) and built with
`FOR JSON`. A key filled from the editor's PLC panel carries its path, such
as `Types.Recipe.Speed`: in a JSON path it is quoted,
`'$."Types.Recipe.Speed"'`, or SQL Server reads it as nested objects.

A whole number is taken into an integer tag however `FOR JSON` writes its
column's type: `5.00` for a `DECIMAL(9,2)`, `5.000000000000000e+000` for a
`FLOAT`. One with a fraction is refused, as an output parameter's is.

The dates of a packet are in the forms `FOR JSON` writes. A `datetimeoffset`
column writes a moment with an offset (`2026-09-25T10:15:00+02:00`), which
the engine refuses, so the procedure converts first, for example
`CAST(x AT TIME ZONE 'Central European Standard Time' AS datetime2)` with
the zone of the PLC's clock.

An array in a packet: `OPENJSON` with its path gives one row per element,
with `[key]` its position from 0:

```sql
INSERT INTO dbo.Weights (Position, Weight)
SELECT CAST([key] AS int), CAST([value] AS real)
FROM OPENJSON(@Inputs, '$.Weights');
```

A packet going back to the PLC builds the array with `STRING_AGG`, in the
order of the positions:

```sql
SET @Outputs = (
    SELECT JSON_QUERY(N'[' + STRING_AGG(CONVERT(nvarchar(40), Weight), N',') WITHIN GROUP (ORDER BY Position) + N']') AS Weights
    FROM dbo.Weights
    FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
```

## Errors

A database transaction the procedure leaves open is rolled back before the
connection is used again: when the procedure fails, DataRelay asks SQL Server
to roll back at once; when the EXECUTE block runs out of time, it closes the
connection instead, and SQL Server rolls back with the session. Nothing of a
half-done transaction stays locked in DataRelay's connection pool.

A procedure reports an error with `THROW` or `RAISERROR`; its message
arrives in the detail of `ErrorMessage` as the procedure wrote it. The
language of the rest of the detail depends on where the error comes from:

- SqlClient's own sentences ("A network-related or instance-specific
  error…") are in English.
- The `(provider: …)` part at the end, which names the network step that
  failed, is SqlClient's too, and in English on every system.
- A refused login or a database that cannot be opened is in the SQL Server's
  default language: the error happens before the session starts, so
  `Current Language=English` has no effect on it.
- A session SQL Server ends while the procedure runs, as a restart of the
  server does, is `ProcedureFailed`, never `DatabaseUnreachable`: the
  procedure may have committed before the session ended, while
  `DatabaseUnreachable` means the call never reached the server.
- Errors raised while a procedure runs, such as a division by zero or a
  failed conversion, follow the session's language, which by default is the
  login's language. DataRelay leaves it alone. To get them in English, add
  `Current Language=English` to the connection string, or change the login's
  default language in SQL Server. Either one also changes how SQL Server reads
  dates written as text (the language also sets the date order,
  `DATEFORMAT`), so first check the procedures that convert such dates.
