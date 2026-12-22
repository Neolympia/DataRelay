namespace DataRelay.Engine.Pieces;

// A tag that has cleared validation: an address its controller accepts, in
// the form the controller gives it, one of the controller's types, and a
// length exactly when the type takes one. With Elements it is an array of
// its type, that many elements from Start, read and written as one node; an
// array of a type whose arrays are binary is one binary value.
public sealed record PlcTag(string Address, PlcType Type, int? MaxLength, int? Elements = null, int Start = 0);
