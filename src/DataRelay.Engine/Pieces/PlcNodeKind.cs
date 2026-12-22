namespace DataRelay.Engine.Pieces;

// What a node of the browsed tree is, which says whether it opens. A
// container only holds tags, and is no tag itself.
public enum PlcNodeKind
{
    Container,
    Structure,
    Array,
    Value
}
