namespace DataRelay.Engine.Pieces;

// A value on its way to a tag; the tag says where, of what type and, for an
// array, which elements.
public sealed record PlcValueWrite(PlcTag Tag, object? Value);
