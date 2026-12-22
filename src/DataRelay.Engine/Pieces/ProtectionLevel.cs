namespace DataRelay.Engine.Pieces;

// How well one choice of a protocol's field protects the link to the PLC, as
// the page shows it beside the choice: the protocol says it, as only it knows
// what its choices are made of.
public enum ProtectionLevel
{
    Standard,
    High,
    Highest
}
