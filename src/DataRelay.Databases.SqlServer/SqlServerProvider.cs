using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging;

namespace DataRelay.Databases.SqlServer;

// SQL Server as the catalog lists it: the "sqlServer" section it reads, and
// what keeps, reads and runs its procedures.
public sealed class SqlServerProvider : IDatabaseProvider
{
    public string Name => SqlServerLinkConfig.Section;

    public string Label => "piece.sqlServer";

    public string Title => "SQL Server";

    // Its section has no field, and the credential's rules are the
    // engine's; its own errors are about the types it reads.
    public IReadOnlyList<string> Codes { get; } = [SqlParameterTypes.TypeUnknown];

    public IParameterTypes Types { get; } = new SqlParameterTypes();

    public IConnectionFormat Format { get; } = new SqlConnectionFormat();

    public IConnectionCheck Check { get; } = new SqlConnectionCheck();

    public IProcedureSignatureReader Signatures { get; } = new ProcedureSignatureReader();

    public DatabaseConnection? Parse(JsonElement section, string path, List<ConfigurationError> errors) =>
        SectionReader.Read<SqlServerLinkConfig>(section, path, errors) is null ? null : new SqlServerConnection();

    public JsonElement Rewritten(JsonElement section) => SectionReader.Rewritten<SqlServerLinkConfig>(section);

    public JsonElement NewSection() => StationConfigJson.Section(new SqlServerLinkConfig());

    public IProcedureExecutorFactory ExecutorsWith(ILoggerFactory loggerFactory) =>
        new SqlProcedureExecutorFactory(loggerFactory);
}
