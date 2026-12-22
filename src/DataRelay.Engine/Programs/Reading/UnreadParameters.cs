using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// The parameters of a station whose database names no provider: a name is
// only trimmed, since the mark a database's spelling may add is the
// database's to know, and no type is read or refused.
internal sealed class UnreadParameters : ParameterRules
{
    public static UnreadParameters Instance { get; } = new();

    private UnreadParameters()
    {
    }

    public override string Named(string? written) => written?.Trim() ?? string.Empty;

    public override string Shown(string parameter) => parameter;

    public override ParameterRule? Read(string? type, string path, List<ConfigurationError> errors) => UnreadParameter.Instance;
}
