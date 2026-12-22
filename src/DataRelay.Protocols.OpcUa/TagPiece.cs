using DataRelay.Engine.Pieces;

namespace DataRelay.Protocols.OpcUa;

// One node of one request: the tag at Index of the list asked for, whole, or
// a slice of its elements from Offset, which Tag then names alone.
public readonly record struct TagPiece(int Index, PlcTag Tag, int Offset, bool Slice);
