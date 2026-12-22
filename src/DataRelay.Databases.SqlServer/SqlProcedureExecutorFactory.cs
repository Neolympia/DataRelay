using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging;

namespace DataRelay.Databases.SqlServer;

// Makes an executor when a station first connects to its PLC; the station
// keeps it, and its connection string, until it stops.
internal sealed class SqlProcedureExecutorFactory(ILoggerFactory loggerFactory) : IProcedureExecutorFactory
{
    public IProcedureExecutor Create(Secret connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return new SqlProcedureExecutor(connection, loggerFactory.CreateLogger<SqlProcedureExecutor>());
    }

    // An executor of another provider never reaches here: a station that
    // changes provider is replaced whole (Station.SharesStationSettingsWith).
    public bool IsCurrent(IProcedureExecutor executor, Secret connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return executor is not SqlProcedureExecutor sql || sql.ConnectsWith(connection);
    }
}
