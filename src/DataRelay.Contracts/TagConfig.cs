namespace DataRelay.Contracts;

// A PLC tag as a block names it: where it is and what it holds. MaxLength
// belongs to a text type, as the PLC declares a text with its length.
public sealed record TagConfig(string? Address, [property: PlcTypeName] string? Type, int? MaxLength = null);
