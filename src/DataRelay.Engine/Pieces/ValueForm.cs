using System.Diagnostics.CodeAnalysis;

namespace DataRelay.Engine.Pieces;

// The form a value takes in the engine, whatever a controller or a database
// calls its type: each is held in one CLR type, which the name gives for the
// numbers. A decimal is a number kept in its decimal digits, as a database's
// exact numbers are, up to the 28 or 29 System.Decimal holds; no controller
// so far has one. A duration and a time of day count milliseconds, a date is a
// DateTime at midnight, a moment a DateTime, a moment with its offset from
// UTC a DateTimeOffset.
[SuppressMessage(
    "Naming",
    "CA1720:Identifier contains type name",
    Justification = "Each number is named by the CLR type that holds it.")]
public enum ValueForm
{
    Bit,
    Int8,
    UInt8,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Single,
    Double,
    Decimal,
    Character,
    Text,
    Date,
    TimeOfDay,
    Duration,
    Moment,
    MomentWithOffset
}
