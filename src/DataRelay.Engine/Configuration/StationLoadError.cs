using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

public sealed record StationLoadError(string File, ConfigurationError Error)
{
    public override string ToString() => $"{File}: {Error}";
}
