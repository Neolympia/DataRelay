using DataRelay.Engine.Pieces;

namespace DataRelay.Protocols.OpcUa.Siemens;

// A variable's place in the browsed tree, from its data type and dimensions.
internal readonly record struct S7Shape(PlcNodeKind Kind, PlcType? Type, int? Elements);
