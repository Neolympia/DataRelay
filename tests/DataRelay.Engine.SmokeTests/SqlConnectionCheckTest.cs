using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// What a real SQL Server answers when asked whether a connection opens.
public sealed class SqlConnectionCheckTest(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private static readonly IConnectionCheck Check = new SqlServerProvider().Check;

    // Each way a connection fails is told apart from the others: the login
    // turned away, the database missing though the login is good, the
    // server's own certificate not trusted, and nobody there. Risk: somebody
    // sent to look at the network for a mistyped password, or a good login
    // held back as if it were wrong.
    [Fact]
    public async Task EachFailure_IsToldApart()
    {
        sql.SkipWhenAbsent();

        Assert.Equal(ConnectionStanding.Online, await StandingAsync(_ => { }));
        Assert.Equal(ConnectionStanding.LoginRefused, await StandingAsync(to =>
        {
            to.IntegratedSecurity = false;
            to.UserID = "DataRelayNoSuchLogin";
            to.Password = "not-a-password";
        }));
        Assert.Equal(ConnectionStanding.DatabaseRefused, await StandingAsync(to => to.InitialCatalog = $"DataRelayMissing_{Guid.NewGuid():N}"));
        Assert.Equal(ConnectionStanding.CertificateRefused, await StandingAsync(to => to.TrustServerCertificate = false));
        Assert.Equal(ConnectionStanding.Unreachable, await StandingAsync(to =>
        {
            to.DataSource = "127.0.0.1,1";
            to.ConnectTimeout = 2;
        }));
    }

    private async Task<ConnectionStanding> StandingAsync(Action<SqlConnectionStringBuilder> change)
    {
        var to = new SqlConnectionStringBuilder(sql.ConnectionString);
        change(to);
        ConnectionAnswer answer = await Check.AskAsync(new Secret(to.ConnectionString), TestContext.Current.CancellationToken);
        Assert.Equal(answer.Standing == ConnectionStanding.Online, answer.Detail is null);
        return answer.Standing;
    }
}
