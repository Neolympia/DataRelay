using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

// Warnings never stop a station: a datum read and never used, an end that
// tells the PLC nothing. They come back so the editor can show them.
public sealed record StationParseResult(Station? Station, IReadOnlyList<ConfigurationError> Errors, IReadOnlyList<ConfigurationError> Warnings)
{
    [MemberNotNullWhen(true, nameof(Station))]
    public bool Succeeded => Station is not null;
}
