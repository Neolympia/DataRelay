using System.Diagnostics.CodeAnalysis;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Protocols.OpcUa.Siemens;

// One value of a tag between the form an S7-1500's server carries and the
// one a transaction holds: the dates (S7Temporal) and the characters
// (S7Characters) are converted, every other type passes through as the
// server gives it and takes it. Which values a type admits is the
// controller's to say, and the engine checks them; here only what the
// server's encoding can carry is.
internal static class S7Values
{
    // The bytes of one DATE_AND_TIME, which the server carries as an array
    // of bytes rather than a date.
    public const int DateAndTimeLength = 8;

    // Whether a tag's type is that one of the table: a type is always the
    // table's own object, so its reference says which it is, with none of a
    // record's comparisons field by field on every value.
    public static bool Is([NotNullWhen(true)] PlcType? type, SiemensType of) => ReferenceEquals(type, of);

    public static bool Converted(PlcType type) => S7Characters.Carries(type) || S7Temporal.Carries(type);

    public static object? FromServer(object? value, PlcType type, string what) =>
        S7Characters.Carries(type) ? S7Characters.FromServer(value, type, what) : S7Temporal.FromServer(value, type, what);

    public static object ToServer(object value, PlcType type, string what) =>
        S7Characters.Carries(type) ? S7Characters.ToServer(value, type, what) : S7Temporal.ToServer(value, type, what);

    // A value that is none of its tag's type, either way: the run stops
    // with ValueNotConvertible rather than hand on another value.
    public static TransactionException NotFitting(string detail) =>
        new(new TransactionError(ErrorCode.ValueNotConvertible, detail));
}
