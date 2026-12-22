using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// The parameters as the station's database provider reads their types.
internal sealed class TypedParameters(IParameterTypes types) : ParameterRules
{
    public override string Named(string? written) => written is null ? string.Empty : types.Named(written);

    public override string Shown(string parameter) => types.Shown(parameter);

    public override ParameterRule? Read(string? type, string path, List<ConfigurationError> errors) =>
        types.Parse(type, path, errors) is { } read ? new TypedParameter(read, type?.Trim() ?? string.Empty, types) : null;
}
