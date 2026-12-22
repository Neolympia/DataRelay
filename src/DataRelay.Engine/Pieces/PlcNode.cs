namespace DataRelay.Engine.Pieces;

// One node of a PLC as the browse shows it. Type is the type a transaction
// would give it, or null when DataRelay cannot read or write it; TypeName is
// what the PLC calls the type either way, so an unknown one is named rather
// than hidden. MaxLength is known for a text only inside a structure, whose
// type declares it; Elements counts an array's elements, and an array with a
// Type is also a tag taken whole.
public sealed record PlcNode(
    string Name,
    string Address,
    PlcNodeKind Kind,
    string TypeName,
    PlcType? Type = null,
    int? MaxLength = null,
    int? Elements = null)
{
    public bool Expandable => Kind is not PlcNodeKind.Value;
}
