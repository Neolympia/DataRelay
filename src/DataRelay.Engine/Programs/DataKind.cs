using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs;

// What kind of value a datum, a tag or a parameter holds: its family, and
// whether it is an array of values of that family. A value goes only where
// the same shape is expected: an array never into one value, nor the reverse.
public readonly record struct DataKind(ValueFamily Family, bool IsArray);
