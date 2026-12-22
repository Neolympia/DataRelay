using System.Data;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// Proves the SqlClient stack can call a stored procedure with input and output
// parameters against a real SQL Server. Like the OPC UA smoke test this runs
// none of DataRelay's own logic; it pins down the ADO.NET usage the engine's
// database side will be built on.
public sealed class StoredProcedureSmokeTest(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    // SqlClient called as the engine uses it passes input parameters to a
    // stored procedure and returns its output parameters and its return
    // value. It pins down the ADO.NET usage the executor is built on, so a
    // change in the driver shows up here and not in a plant.
    [Fact]
    public async Task CallWithInputs_ReturnsOutputsAndReturnValue()
    {
        sql.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using var connection = new SqlConnection(sql.ConnectionString);
        await connection.OpenAsync(ct);

        await using var command = new SqlCommand(SqlServerFixture.EchoProcedureName, connection)
        {
            CommandType = CommandType.StoredProcedure
        };

        command.Parameters.Add(new SqlParameter("@Input", SqlDbType.Int) { Value = 21 });
        command.Parameters.Add(new SqlParameter("@Label", SqlDbType.NVarChar, 64) { Value = "station-a" });

        SqlParameter doubled = command.Parameters.Add(new SqlParameter("@Doubled", SqlDbType.Int)
        {
            Direction = ParameterDirection.Output
        });
        SqlParameter labelUpper = command.Parameters.Add(new SqlParameter("@LabelUpper", SqlDbType.NVarChar, 64)
        {
            Direction = ParameterDirection.Output
        });
        SqlParameter returnValue = command.Parameters.Add(new SqlParameter("@ReturnValue", SqlDbType.Int)
        {
            Direction = ParameterDirection.ReturnValue
        });

        await command.ExecuteNonQueryAsync(ct);

        Assert.Equal(42, doubled.Value);
        Assert.Equal("STATION-A", labelUpper.Value);
        Assert.Equal(0, returnValue.Value);
    }
}
