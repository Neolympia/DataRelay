using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Databases.SqlServer;

// The types of SQL Server's parameters as an execute block writes them, and
// how a parameter is named: with the @ T-SQL puts before it, which a station
// may write or leave out.
internal sealed class SqlParameterTypes : IParameterTypes
{
    public const string TypeUnknown = "config.execute.sqlTypeUnknown";

    public string Label => "piece.sqlServer.parameterType";

    public string UnboundedText => "nvarchar(max)";

    public ParameterType? Parse(string? text, string path, List<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (SqlType.TryParse(text, out SqlType? type))
        {
            return type;
        }

        errors.Add(new ConfigurationError(
            path,
            TypeUnknown,
            $"'{text}' is not a SQL Server type this version reads, such as int, bit or nvarchar(64).",
            new Dictionary<string, object> { ["text"] = text ?? string.Empty }));
        return null;
    }

    public string Shown(string parameter) => "@" + parameter;

    public string Named(string written) => written.Trim().TrimStart('@');
}
