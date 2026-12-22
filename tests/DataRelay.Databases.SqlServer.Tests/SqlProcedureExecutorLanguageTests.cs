using System.Globalization;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

public sealed class SqlProcedureExecutorLanguageTests
{
    // What SqlClient itself says about a failed connection stays in English
    // whatever the machine's language, tried with three languages SqlClient
    // ships translations for, on a closed local port. The detail goes into the
    // message written to the PLC, which is English only: a translated one would
    // differ from plant to plant, and a language past Latin-1 would reach a
    // String tag as question marks.
    // Without a pool: a pool that failed would answer every language with the
    // error it kept from the first.
    [Theory]
    [InlineData("it-IT")]
    [InlineData("de-DE")]
    [InlineData("ja-JP")]
    public async Task ConnectionFailure_IsReportedInEnglish(string machineLanguage)
    {
        var executor = new SqlProcedureExecutor(
            new Secret("Server=127.0.0.1,1;Connect Timeout=3;Pooling=false;Encrypt=false"),
            NullLogger<SqlProcedureExecutor>.Instance);
        var call = new ProcedureCall("dbo.Unreached", [], []);

        CultureInfo before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(machineLanguage);

            TransactionException failure = await Assert.ThrowsAsync<TransactionException>(
                () => executor.CallAsync(call, TestContext.Current.CancellationToken));

            Assert.Equal(ErrorCode.DatabaseUnreachable, failure.Error.Code);
            Assert.Contains("network-related", failure.Error.Detail, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}
