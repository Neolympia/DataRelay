using System.Text.Json;

namespace DataRelay.Contracts;

// One station maps to exactly one PLC and one database.
// Transactions are evaluated independently and concurrently against the same
// PLC session - ordering between them is not guaranteed.
//
// MaxConcurrentExecutions bounds how many stored procedures this station has
// in flight at once; past what the database absorbs, more parallelism is just
// queueing with extra steps. Absent, a conservative default applies.
//
// Controller says what kind of PLC this is, and with it how tags are
// addressed; Plc says how it is reached, Database where its procedures run
// and with which credential. Each of those two holds one section, named by
// the piece that reads it (a protocol, a database provider) and kept here as
// written: the contracts know no piece, so a new one changes nothing in them.
//
// Like every contract, it holds the file as written, so any of it may be
// missing; the parser says what is.
public sealed record StationConfig(
    string? Name,
    string? Controller,
    IReadOnlyDictionary<string, JsonElement>? Plc,
    DatabaseConfig? Database,
    PhaseTimeoutsConfig? Timeouts,
    IReadOnlyList<TransactionConfig?>? Transactions,
    int? MaxConcurrentExecutions = null);
